using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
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
        private readonly ILogger<PhotoCacheCleanupService> _logger;

        private readonly string _cacheRoot;
        private readonly string _thumbnailRoot;
        private readonly string _previewRoot;

        private const int BatchSize = 1000;

        private static readonly TimeSpan MinimumFileAge = TimeSpan.FromHours(24);

        private static readonly Regex CacheFilePattern = new(
            @"^[a-f0-9]{64}-[a-zA-Z0-9_-]+\.jpg$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public PhotoCacheCleanupService(IPhotoRepository repository, IPhotoOperationGuard operationGuard, IPhotoCacheGuard cacheGuard, IOptions<PhotoOptions> options, ILogger<PhotoCacheCleanupService> logger)
        {
            _repository = repository;
            _operationGuard = operationGuard;
            _cacheGuard = cacheGuard;
            _logger = logger;

            if (string.IsNullOrWhiteSpace(options.Value.CachePath) || !Path.IsPathFullyQualified(options.Value.CachePath))
                throw new InvalidOperationException("Photos:CachePath must be an absolute path.");

            _cacheRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Value.CachePath));
            _thumbnailRoot = Path.Combine(_cacheRoot, "thumbnails");
            _previewRoot = Path.Combine(_cacheRoot, "previews");

            var photoRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Value.RootPath));

            if (PathsOverlap(_cacheRoot, photoRoot))
                throw new InvalidOperationException("Photo cache and original photo paths must not overlap.");

            if (string.Equals(_cacheRoot, Path.GetPathRoot(_cacheRoot), StringComparison.Ordinal))
                throw new InvalidOperationException("The filesystem root cannot be used as a photo cache.");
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

            ValidateDirectory(_cacheRoot);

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
            try
            {
                ValidateDirectory(rootPath);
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
                RecurseSubdirectories = true,
                IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            foreach (var filePath in Directory.EnumerateFiles(rootPath, "*", enumerationOptions))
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
                    result.SkippedFiles++;
                }
                catch (DirectoryNotFoundException)
                {
                    result.SkippedFiles++;
                }
                catch (IOException ex)
                {
                    result.FailedFiles++;

                    _logger.LogWarning(ex, "Failed to process cache file: {FilePath}", filePath);
                }
                catch (UnauthorizedAccessException ex)
                {
                    result.FailedFiles++;

                    _logger.LogWarning(ex, "Access denied for cache file: {FilePath}", filePath);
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

            var attributes = File.GetAttributes(fullPath);

            if ((attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.Directory) != 0)
            {
                result.SkippedFiles++;
                return;
            }

            var fileInfo = new FileInfo(fullPath);

            if (fileInfo.LastWriteTimeUtc >= cutoff)
            {
                result.SkippedFiles++;
                return;
            }

            var sizeBytes = fileInfo.Length;

            if (isThumbnail)
                result.OrphanedThumbnails++;
            else
                result.OrphanedPreviews++;

            result.OrphanedBytes += sizeBytes;

            if (dryRun)
                return;

            token.ThrowIfCancellationRequested();

            ValidateDirectory(Path.GetDirectoryName(fullPath)!);

            if (referencedPaths.Contains(relativePath))
                return;

            var currentAttributes = File.GetAttributes(fullPath);

            if ((currentAttributes & FileAttributes.ReparsePoint) != 0 || (currentAttributes & FileAttributes.Directory) != 0)
                throw new InvalidOperationException("Cache file type changed during cleanup.");

            fileInfo.Refresh();

            if (fileInfo.LastWriteTimeUtc >= cutoff || fileInfo.Length != sizeBytes)
            {
                result.SkippedFiles++;
                return;
            }

            token.ThrowIfCancellationRequested();

            File.Delete(fullPath);

            if (isThumbnail)
                result.DeletedThumbnails++;
            else
                result.DeletedPreviews++;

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

        private static bool PathsOverlap(string first, string second)
        {
            if (string.Equals(first, second, StringComparison.Ordinal))
                return true;

            var firstPrefix = Path.TrimEndingDirectorySeparator(first) + Path.DirectorySeparatorChar;
            var secondPrefix = Path.TrimEndingDirectorySeparator(second) + Path.DirectorySeparatorChar;

            return first.StartsWith(secondPrefix, StringComparison.Ordinal) || second.StartsWith(firstPrefix, StringComparison.Ordinal);
        }

        private static void ValidateDirectory(string path)
        {
            DirectoryInfo? directory = new DirectoryInfo(path);

            while (directory != null)
            {
                var attributes = File.GetAttributes(directory.FullName);

                if ((attributes & FileAttributes.Directory) == 0)
                    throw new InvalidOperationException($"Cache path is not a directory: {directory.FullName}");

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException($"Symbolic links are not supported in cache paths: {directory.FullName}");

                directory = directory.Parent;
            }
        }
    }
}