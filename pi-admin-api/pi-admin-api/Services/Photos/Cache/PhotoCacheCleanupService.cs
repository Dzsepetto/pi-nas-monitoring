using System.Text.RegularExpressions;
using pi_admin_api.Models.Photos;
using pi_admin_api.Repositories.Interfaces;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoCacheCleanupService : IPhotoCacheCleanupService
    {
        private readonly IPhotoRepository _repository;
        private readonly IPhotoOperationGuard _operationGuard;
        private readonly IPhotoCacheGuard _cacheGuard;
        private readonly IPhotoCacheStorageGuard _storageGuard;
        private readonly ILogger<PhotoCacheCleanupService> _logger;
        private readonly IPhotoPreviewCacheService _previewCacheService;

        private readonly string _cacheRoot;
        private readonly string _thumbnailRoot;
        private readonly string _previewRoot;

        private const int BatchSize = 1000;

        private static readonly TimeSpan MinimumFileAge = TimeSpan.FromHours(24);

        private static readonly Regex CacheFilePattern = new(
            @"^[a-f0-9]{64}-[a-zA-Z0-9_-]+\.jpg$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public PhotoCacheCleanupService(IPhotoRepository repository, IPhotoOperationGuard operationGuard, IPhotoCacheGuard cacheGuard, ILogger<PhotoCacheCleanupService> logger, IPhotoPreviewCacheService previewCacheService, IPhotoCacheStorageGuard storageGuard)
        {
            _repository = repository;
            _operationGuard = operationGuard;
            _cacheGuard = cacheGuard;
            _logger = logger;
            _previewCacheService = previewCacheService;
            _storageGuard = storageGuard;

            _cacheRoot = _storageGuard.CacheRoot;
            _thumbnailRoot = Path.Combine(_cacheRoot, "thumbnails");
            _previewRoot = Path.Combine(_cacheRoot, "previews");
        }

        public Task<PhotoCacheCleanupResult> ScanAsync(CancellationToken cancellationToken = default)
        {
            return RunAsync(true, cancellationToken);
        }

        public Task<PhotoCacheCleanupResult> CleanupAsync(CancellationToken cancellationToken = default)
        {
            return RunAsync(false, cancellationToken);
        }

        private async Task<PhotoCacheCleanupResult> RunAsync(bool dryRun, CancellationToken token)
        {
            using var operationLease = _operationGuard.TryAcquire("CacheCleanup");

            if (operationLease == null)
                throw new InvalidOperationException("Another photo operation is already running.");

            return await ProcessWithCacheLockAsync(dryRun, token);
        }

        public Task<PhotoCacheCleanupResult> ScanDuringSyncAsync(CancellationToken cancellationToken = default)
        {
            return ProcessWithCacheLockAsync(true, cancellationToken);
        }

        private async Task<PhotoCacheCleanupResult> ProcessWithCacheLockAsync(bool dryRun, CancellationToken token)
        {
            using var cacheLease = await _cacheGuard.AcquireAsync(token);

            return await Task.Run(() => ProcessCache(dryRun, token), token);
        }

        private PhotoCacheCleanupResult ProcessCache(bool dryRun, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            _storageGuard.ValidateStorage();

            var result = new PhotoCacheCleanupResult
            {
                DryRun = dryRun,
                StartedAt = DateTime.UtcNow
            };

            var referencedThumbnails = new HashSet<string>(StringComparer.Ordinal);
            var referencedPreviews = new HashSet<string>(StringComparer.Ordinal);

            LoadReferencedPaths(referencedThumbnails, referencedPreviews, token);

            var cutoff = DateTime.UtcNow.Subtract(MinimumFileAge);

            ProcessDirectory(_thumbnailRoot, referencedThumbnails, true, dryRun, cutoff, result, token);
            ProcessDirectory(_previewRoot, referencedPreviews, false, dryRun, cutoff, result, token);

            _storageGuard.ValidateStorage();

            result.FinishedAt = DateTime.UtcNow;

            _logger.LogInformation("Photo cache cleanup completed. DryRun: {DryRun}, Scanned: {Scanned}, Orphaned: {Orphaned}, Deleted: {Deleted}, FreedBytes: {FreedBytes}, Failed: {Failed}", dryRun, result.ScannedFiles, result.OrphanedFiles, result.DeletedFiles, result.FreedBytes, result.FailedFiles);

            return result;
        }

        private void LoadReferencedPaths(HashSet<string> thumbnails, HashSet<string> previews, CancellationToken token)
        {
            string? afterId = null;
            long loadedPhotos = 0;

            var expectedCount = _repository.GetCount();

            while (true)
            {
                token.ThrowIfCancellationRequested();

                var batch = _repository.GetThumbnailBatch(afterId, BatchSize);

                if (batch.Count == 0)
                    break;

                foreach (var photo in batch)
                {
                    token.ThrowIfCancellationRequested();

                    if (!string.IsNullOrWhiteSpace(photo.ThumbnailPath))
                        thumbnails.Add(NormalizeRelativePath(photo.ThumbnailPath));

                    if (!string.IsNullOrWhiteSpace(photo.PreviewPath))
                        previews.Add(NormalizeRelativePath(photo.PreviewPath));

                    loadedPhotos++;
                }

                afterId = batch[^1].Id;
            }

            if (loadedPhotos != expectedCount || _repository.GetCount() != expectedCount)
                throw new InvalidOperationException("Photo database changed during cache reference loading.");

            if (loadedPhotos == 0)
                throw new InvalidOperationException("Cache cleanup blocked because the photo database is empty.");
        }

        private void ProcessDirectory(string rootPath, HashSet<string> referencedPaths, bool isThumbnail, bool dryRun, DateTime cutoff, PhotoCacheCleanupResult result, CancellationToken token)
        {
            _storageGuard.ValidateStorage();

            try
            {
                _storageGuard.ValidateDirectory(rootPath);
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (FileNotFoundException)
            {
                return;
            }

            var enumerationOptions = new EnumerationOptions
            {
                RecurseSubdirectories = false,
                IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            foreach (var directory in Directory.EnumerateDirectories(rootPath, "*", enumerationOptions))
            {
                token.ThrowIfCancellationRequested();

                var directoryName = Path.GetFileName(directory);

                if (directoryName.Length != 2 || !directoryName.All(Uri.IsHexDigit))
                    continue;

                _storageGuard.ValidateDirectory(directory);

                foreach (var filePath in Directory.EnumerateFiles(directory, "*", enumerationOptions))
                {
                    token.ThrowIfCancellationRequested();

                    result.ScannedFiles++;

                    var relativePath = NormalizeRelativePath(Path.GetRelativePath(rootPath, filePath));

                    if (referencedPaths.Contains(relativePath))
                    {
                        result.ReferencedFiles++;
                        continue;
                    }

                    if (!IsValidCacheFile(relativePath))
                    {
                        result.SkippedFiles++;
                        continue;
                    }

                    try
                    {
                        ProcessFile(filePath, rootPath, referencedPaths, relativePath, isThumbnail, dryRun, cutoff, result, token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (FileNotFoundException)
                    {
                        _storageGuard.ValidateStorage();
                        result.SkippedFiles++;
                    }
                    catch (DirectoryNotFoundException)
                    {
                        _storageGuard.ValidateStorage();
                        result.SkippedFiles++;
                    }
                    catch (IOException ex)
                    {
                        _storageGuard.ValidateStorage();

                        result.FailedFiles++;

                        _logger.LogWarning(ex, "Failed to process cache file: {FilePath}", filePath);
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        _storageGuard.ValidateStorage();

                        result.FailedFiles++;

                        _logger.LogWarning(ex, "Access denied for cache file: {FilePath}", filePath);
                    }
                }
            }
        }

        private void ProcessFile(string filePath, string rootPath, HashSet<string> referencedPaths, string relativePath, bool isThumbnail, bool dryRun, DateTime cutoff, PhotoCacheCleanupResult result, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            var fullPath = Path.GetFullPath(filePath);
            var rootPrefix = Path.TrimEndingDirectorySeparator(rootPath) + Path.DirectorySeparatorChar;

            if (!fullPath.StartsWith(rootPrefix, StringComparison.Ordinal))
                throw new InvalidOperationException("Cache file is outside the configured cache directory.");

            _storageGuard.ValidateFile(fullPath);

            var fileInfo = new FileInfo(fullPath);

            if (fileInfo.LastWriteTimeUtc >= cutoff)
            {
                result.SkippedFiles++;
                return;
            }

            var sizeBytes = fileInfo.Length;
            var lastWriteTime = fileInfo.LastWriteTimeUtc;

            if (isThumbnail)
                result.OrphanedThumbnails++;
            else
                result.OrphanedPreviews++;

            result.OrphanedBytes += sizeBytes;

            if (dryRun)
                return;

            token.ThrowIfCancellationRequested();

            _storageGuard.ValidateFile(fullPath);

            if (referencedPaths.Contains(relativePath))
                return;

            var photoId = Path.GetFileName(fullPath)[..64];
            var currentPhoto = _repository.GetById(photoId);

            var currentPath = isThumbnail ? currentPhoto?.ThumbnailPath : currentPhoto?.PreviewPath;

            if (!string.IsNullOrWhiteSpace(currentPath) && NormalizeRelativePath(currentPath) == relativePath)
            {
                result.SkippedFiles++;
                return;
            }

            fileInfo.Refresh();

            if (fileInfo.LastWriteTimeUtc >= cutoff || fileInfo.LastWriteTimeUtc != lastWriteTime || fileInfo.Length != sizeBytes)
            {
                result.SkippedFiles++;
                return;
            }

            token.ThrowIfCancellationRequested();

            _storageGuard.ValidateFile(fullPath);

            File.Delete(fullPath);

            if (isThumbnail)
            {
                result.DeletedThumbnails++;
            }
            else
            {
                _previewCacheService.InvalidateCacheSize();
                result.DeletedPreviews++;
            }

            result.FreedBytes += sizeBytes;
        }

        private static bool IsValidCacheFile(string relativePath)
        {
            var segments = relativePath.Split('/');

            if (segments.Length != 2)
                return false;

            var directory = segments[0];
            var fileName = segments[1];

            if (directory.Length != 2 || !directory.All(Uri.IsHexDigit))
                return false;

            if (!CacheFilePattern.IsMatch(fileName))
                return false;

            return fileName.StartsWith(directory, StringComparison.Ordinal);
        }

        private static string NormalizeRelativePath(string path)
        {
            var normalized = path.Replace('\\', '/');

            if (Path.IsPathRooted(normalized) || normalized.Contains(':') || normalized.Contains('\0'))
                throw new InvalidOperationException("Invalid cache relative path.");

            if (normalized.Split('/').Any(segment => string.IsNullOrWhiteSpace(segment) || segment == "." || segment == ".."))
                throw new InvalidOperationException("Invalid cache path segment.");

            return normalized;
        }
    }
}