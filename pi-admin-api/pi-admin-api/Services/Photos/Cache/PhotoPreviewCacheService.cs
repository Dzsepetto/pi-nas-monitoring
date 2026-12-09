using pi_admin_api.Models.Photos;
using pi_admin_api.Services.Interfaces;
using pi_admin_api.Repositories.Interfaces;
using System.Text.RegularExpressions;
using pi_admin_api.Models.Configuration;

namespace pi_admin_api.Services
{
    public class PhotoPreviewCacheService : IPhotoPreviewCacheService
    {
        private readonly PhotoCacheConfig _config;
        private readonly IPhotoCacheStorageGuard _storageGuard;
        private readonly string _cacheRoot;
        private readonly string _previewRoot;
        private readonly IPhotoRepository _repository;
        private readonly ILogger<PhotoPreviewCacheService> _logger;

        private const int InitializationBatchSize = 1000;
        private static readonly TimeSpan CacheSizeRefreshInterval = TimeSpan.FromMinutes(30);

        private long? _trackedCacheSize;
        private DateTime _lastCacheSizeRefresh = DateTime.MinValue;
        private bool _metadataInitialized;

        private const int MaxEvictionBatches = 100;

        private static readonly Regex PreviewFileNamePattern = new(@"^[a-f0-9]{64}-[a-zA-Z0-9_-]+\.jpg$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public PhotoPreviewCacheService(INasConfigService nasConfigService, IPhotoCacheStorageGuard storageGuard, IPhotoRepository repository, ILogger<PhotoPreviewCacheService> logger)
        {
            _config = nasConfigService.GetPhotoCacheConfig();
            _storageGuard = storageGuard;
            _repository = repository;
            _logger = logger;

            _cacheRoot = _storageGuard.CacheRoot;
            _previewRoot = Path.Combine(_cacheRoot, "previews");
        }
        public long GetActualCacheSize(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _storageGuard.ValidateStorage();

            ValidateDirectoryPath(_cacheRoot);

            if (!Directory.Exists(_previewRoot))
                return 0;

            ValidateDirectoryPath(_previewRoot);
            EnsureNoNestedMounts();

            var directories = new Stack<string>();
            directories.Push(_previewRoot);

            long totalBytes = 0;

            while (directories.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var directory = directories.Pop();

                ValidateDirectoryPath(directory);

                foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var attributes = File.GetAttributes(entry);

                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException($"Unexpected symbolic link in preview cache: {entry}");

                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        directories.Push(entry);
                        continue;
                    }

                    totalBytes = checked(totalBytes + new FileInfo(entry).Length);
                }
            }

            EnsureNoNestedMounts();

            return totalBytes;
        }

        public long GetAvailableFreeSpace()
        {
            return _storageGuard.GetAvailableFreeSpace();
        }

        public long EvictPreviews(long requiredBytes, string? protectedPhotoId = null, CancellationToken cancellationToken = default)
        {
            if (requiredBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(requiredBytes));

            if (requiredBytes == 0)
                return 0;

            cancellationToken.ThrowIfCancellationRequested();

            if (!_trackedCacheSize.HasValue)
                throw new InvalidOperationException("Preview cache size must be initialized before eviction.");

            ValidateDirectoryPath(_cacheRoot);
            EnsureNoNestedMounts();

            long freedBytes = 0;
            var deletedFiles = 0;
            var batchSize = Math.Clamp(_config.EvictionBatchSize, 1, 1000);

            for (var batchIndex = 0; batchIndex < MaxEvictionBatches && freedBytes < requiredBytes; batchIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                EnsureNoNestedMounts();

                var batch = _repository.GetOldestPreviews(batchSize);

                if (batch.Count == 0)
                    break;

                var processed = 0;

                foreach (var photo in batch)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (photo.Id == protectedPhotoId)
                        continue;

                    if (TryEvictPreview(photo, out var removedBytes))
                    {
                        processed++;
                        freedBytes = checked(freedBytes + removedBytes);

                        if (removedBytes > 0)
                            deletedFiles++;
                    }

                    if (freedBytes >= requiredBytes)
                        break;
                }

                if (processed == 0)
                    break;
            }

            _logger.LogInformation("Preview cache eviction finished: {DeletedFiles} files, {FreedBytes}/{RequiredBytes} bytes", deletedFiles, freedBytes, requiredBytes);

            if (freedBytes < requiredBytes)
                _logger.LogWarning("Preview cache eviction could not free enough space.");

            return freedBytes;
        }
        public bool EnsureCapacity(long incomingBytes, string? protectedPhotoId = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _storageGuard.ValidateStorage();

            var cacheSizeBytes = GetTrackedCacheSize(cancellationToken);
            var requiredBytes = GetRequiredFreeBytes(cacheSizeBytes, incomingBytes);

            if (requiredBytes == 0)
                return true;

            _logger.LogInformation("Preview cache eviction required: {RequiredBytes} bytes", requiredBytes);

            EvictPreviews(requiredBytes, protectedPhotoId, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            cacheSizeBytes = GetTrackedCacheSize(cancellationToken);

            var availableFreeSpace = GetAvailableFreeSpace();

            if (incomingBytes > _config.PreviewCacheMaxBytes - cacheSizeBytes || incomingBytes > availableFreeSpace - _config.MinimumFreeSpaceBytes)
            {
                _logger.LogWarning("Insufficient preview cache capacity after eviction.");
                return false;
            }

            return true;
        }
        private bool TryEvictPreview(PhotoEntity photo, out long removedBytes)
        {
            removedBytes = 0;

            if (string.IsNullOrWhiteSpace(photo.PreviewPath))
                return false;

            var currentPhoto = _repository.GetById(photo.Id);

            if (currentPhoto == null || currentPhoto.PreviewPath != photo.PreviewPath || currentPhoto.PreviewLastAccessedAt != photo.PreviewLastAccessedAt || currentPhoto.IndexedAt != photo.IndexedAt)
                return false;

            try
            {
                var fullPath = GetSafePreviewPath(currentPhoto.PreviewPath);

                if (fullPath == null)
                    return false;

                EnsureNoNestedMounts();

                FileAttributes attributes;

                try
                {
                    attributes = File.GetAttributes(fullPath);
                }
                catch (FileNotFoundException)
                {
                    InvalidateCacheSize();
                    return _repository.UpdatePreview(currentPhoto, null, null);
                }
                catch (DirectoryNotFoundException)
                {
                    InvalidateCacheSize();
                    return _repository.UpdatePreview(currentPhoto, null, null);
                }

                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    return false;

                var fileName = Path.GetFileName(fullPath);

                if (!fileName.StartsWith(currentPhoto.Id + "-", StringComparison.Ordinal))
                    return false;

                var sizeBytes = new FileInfo(fullPath).Length;

                ValidateDirectoryPath(Path.GetDirectoryName(fullPath)!);
                EnsureNoNestedMounts();

                _storageGuard.ValidateFile(fullPath);

                if (!_repository.UpdatePreview(currentPhoto, null, null))
                    return false;

                _storageGuard.ValidateFile(fullPath);

                File.Delete(fullPath);

                RegisterDeletedFile(sizeBytes);

                removedBytes = sizeBytes;

                return true;
            }
            catch (IOException ex)
            {
                InvalidateCacheSize();

                _logger.LogWarning(ex, "Failed to evict preview: {PhotoId}", photo.Id);

                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                InvalidateCacheSize();

                _logger.LogWarning(ex, "Access denied during preview eviction: {PhotoId}", photo.Id);

                return false;
            }
        }
        public long GetRequiredFreeBytes(long cacheSizeBytes, long incomingBytes, bool incomingAlreadyOnDisk = false)
        {
            if (cacheSizeBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(cacheSizeBytes));

            if (incomingBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(incomingBytes));

            if (incomingBytes > _config.PreviewCacheMaxBytes)
                throw new IOException("Preview exceeds the maximum cache size.");

            var availableFreeSpace = GetAvailableFreeSpace();
            var projectedCacheSize = checked(cacheSizeBytes + incomingBytes);
            var projectedFreeSpace = availableFreeSpace - (incomingAlreadyOnDisk ? 0 : incomingBytes);

            if (projectedCacheSize <= _config.PreviewCacheMaxBytes && projectedFreeSpace >= _config.MinimumFreeSpaceBytes)
                return 0;

            var targetCacheSize = _config.PreviewCacheMaxBytes - _config.EvictionBufferBytes;
            var targetFreeSpace = checked(_config.MinimumFreeSpaceBytes + _config.EvictionBufferBytes);

            var requiredByCacheLimit = Math.Max(0L, projectedCacheSize - targetCacheSize);
            var requiredByFreeSpace = projectedFreeSpace >= targetFreeSpace ? 0L : projectedFreeSpace < 0 && targetFreeSpace > long.MaxValue + projectedFreeSpace ? long.MaxValue : targetFreeSpace - projectedFreeSpace;

            return Math.Max(requiredByCacheLimit, requiredByFreeSpace);
        }

        public long GetTrackedCacheSize(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _storageGuard.ValidateStorage();

            if (!_metadataInitialized)
            {
                InitializePreviewMetadata(cancellationToken);
                _metadataInitialized = true;
            }

            if (!_trackedCacheSize.HasValue || DateTime.UtcNow - _lastCacheSizeRefresh >= CacheSizeRefreshInterval)
            {
                _trackedCacheSize = GetActualCacheSize(cancellationToken);
                _lastCacheSizeRefresh = DateTime.UtcNow;

                _logger.LogInformation("Preview cache size refreshed: {SizeBytes} bytes", _trackedCacheSize.Value);
            }

            return _trackedCacheSize.Value;
        }
        public void RegisterCreatedFile(long sizeBytes)
        {
            if (sizeBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(sizeBytes));

            if (_trackedCacheSize.HasValue)
                _trackedCacheSize = checked(_trackedCacheSize.Value + sizeBytes);
        }
        public void RegisterDeletedFile(long sizeBytes)
        {
            if (sizeBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(sizeBytes));

            if (!_trackedCacheSize.HasValue)
                return;

            if (sizeBytes > _trackedCacheSize.Value)
            {
                InvalidateCacheSize();
                return;
            }

            _trackedCacheSize -= sizeBytes;
        }
        public void InvalidateCacheSize()
        {
            _trackedCacheSize = null;
            _lastCacheSizeRefresh = DateTime.MinValue;
        }
        private static void ValidateDirectoryPath(string path)
        {
            var directory = new DirectoryInfo(path);

            while (directory != null)
            {
                var attributes = File.GetAttributes(directory.FullName);

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"Symbolic links are not allowed in cache paths: {directory.FullName}");

                if ((attributes & FileAttributes.Directory) == 0)
                    throw new IOException($"Invalid cache directory: {directory.FullName}");

                directory = directory.Parent;
            }
        }
        private void InitializePreviewMetadata(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_repository.GetPreviewsWithUnknownSizeCount() == 0)
                return;

            ValidateDirectoryPath(_cacheRoot);
            EnsureNoNestedMounts();

            string? afterId = null;
            long updated = 0;
            long skipped = 0;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var batch = _repository.GetThumbnailBatch(afterId, InitializationBatchSize);

                if (batch.Count == 0)
                    break;

                foreach (var photo in batch)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (string.IsNullOrWhiteSpace(photo.PreviewPath) || photo.PreviewSizeBytes.HasValue)
                        continue;

                    var fullPath = GetSafePreviewPath(photo.PreviewPath);

                    if (fullPath == null)
                    {
                        skipped++;
                        continue;
                    }

                    try
                    {
                        var attributes = File.GetAttributes(fullPath);

                        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                        {
                            skipped++;
                            continue;
                        }

                        var sizeBytes = new FileInfo(fullPath).Length;

                        if (_repository.UpdatePreview(photo, photo.PreviewPath, photo.PreviewLastAccessedAt, sizeBytes))
                            updated++;
                        else
                            skipped++;
                    }
                    catch (FileNotFoundException)
                    {
                        skipped++;
                    }
                    catch (DirectoryNotFoundException)
                    {
                        skipped++;
                    }
                }

                afterId = batch[^1].Id;
            }

            EnsureNoNestedMounts();

            _logger.LogInformation("Preview metadata initialized: {Updated} updated, {Skipped} skipped", updated, skipped);
        }
        public bool HasMinimumFreeSpace()
        {
            return _storageGuard.GetAvailableFreeSpace() >= _config.MinimumFreeSpaceBytes;
        }
        private string? GetSafePreviewPath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath) || relativePath.Contains('\\') || relativePath.Contains(':') || relativePath.Contains('\0'))
                return null;

            var parts = relativePath.Split('/');

            if (parts.Length != 2)
                return null;

            if (parts[0].Length != 2 || !PreviewFileNamePattern.IsMatch(parts[1]))
                return null;

            if (!parts[1].StartsWith(parts[0], StringComparison.Ordinal))
                return null;

            var fullPath = Path.GetFullPath(Path.Combine(_previewRoot, relativePath));
            var prefix = _previewRoot + Path.DirectorySeparatorChar;

            if (!fullPath.StartsWith(prefix, StringComparison.Ordinal))
                return null;

            try
            {
                ValidateDirectoryPath(Path.GetDirectoryName(fullPath)!);
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
            catch (FileNotFoundException)
            {
                return null;
            }

            return fullPath;
        }
        public bool EnsureThumbnailCapacity(long incomingBytes, CancellationToken cancellationToken = default)
        {
            if (incomingBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(incomingBytes));

            cancellationToken.ThrowIfCancellationRequested();

            var availableFreeSpace = GetAvailableFreeSpace();

            if (incomingBytes <= availableFreeSpace - _config.MinimumFreeSpaceBytes)
                return true;

            var targetFreeSpace = checked(_config.MinimumFreeSpaceBytes + _config.EvictionBufferBytes);
            var requiredBytes = checked(targetFreeSpace - availableFreeSpace + incomingBytes);

            GetTrackedCacheSize(cancellationToken);

            _logger.LogInformation("Preview eviction required for thumbnail generation: {RequiredBytes} bytes", requiredBytes);

            EvictPreviews(requiredBytes, cancellationToken: cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            availableFreeSpace = GetAvailableFreeSpace();

            if (incomingBytes > availableFreeSpace - _config.MinimumFreeSpaceBytes)
            {
                _logger.LogWarning("Insufficient free space for thumbnail generation.");

                return false;
            }

            return true;
        }

        private void EnsureNoNestedMounts()
        {
            _storageGuard.ValidateStorage();
        }

    }
}