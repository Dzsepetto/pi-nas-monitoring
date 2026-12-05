using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using pi_admin_api.Models.Configuration;
using pi_admin_api.Models.Photos;
using pi_admin_api.Models.Storage;
using pi_admin_api.Repositories.Interfaces;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoSyncService : IPhotoSyncService
    {
        private readonly IPhotoRepository _repository;
        private readonly IPhotoPendingChangeRepository _pendingRepository;
        private readonly IStorageGuard _storageGuard;
        private readonly INasConfigService _nasConfigService;
        private readonly IPhotoThumbnailService _thumbnailService;
        private readonly IPhotoPreviewService _previewService;
        private readonly ILogger<PhotoSyncService> _logger;
        private readonly IHostApplicationLifetime _lifetime;
        private readonly IPhotoOperationGuard _operationGuard;
        private readonly IPhotoCacheCleanupService _cacheCleanupService;
        private readonly IPhotoWatcherService _watcherService;

        private readonly string _legacyRootPath;

        private const int FullScanBatchSize = 1000;
        private const int StorageValidationInterval = 1000;
        private const int MaximumAutomaticDeletions = 100;

        private readonly object _lock = new();

        private CancellationTokenSource? _cancellation;
        private PhotoSyncStatus _status = new();

        private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".png"] = "image/png",
            [".webp"] = "image/webp",
            [".gif"] = "image/gif",
            [".heic"] = "image/heic",
            [".heif"] = "image/heif",
            [".bmp"] = "image/bmp",
            [".tiff"] = "image/tiff",
            [".tif"] = "image/tiff"
        };

        public PhotoSyncService(IPhotoRepository repository, IPhotoPendingChangeRepository pendingRepository, IStorageGuard storageGuard, INasConfigService nasConfigService, IPhotoThumbnailService thumbnailService, IPhotoPreviewService previewService, IOptions<PhotoOptions> options, ILogger<PhotoSyncService> logger, IHostApplicationLifetime lifetime, IPhotoOperationGuard operationGuard, IPhotoCacheCleanupService cacheCleanupService, IPhotoWatcherService watcherService)
        {
            _repository = repository;
            _pendingRepository = pendingRepository;
            _storageGuard = storageGuard;
            _nasConfigService = nasConfigService;
            _thumbnailService = thumbnailService;
            _previewService = previewService;
            _logger = logger;
            _lifetime = lifetime;
            _legacyRootPath = Path.GetFullPath(options.Value.RootPath);
            _operationGuard = operationGuard;
            _cacheCleanupService = cacheCleanupService;
            _watcherService = watcherService;
        }

        public bool Start(PhotoSyncMode mode)
        {
            lock (_lock)
            {
                if (_status.IsRunning || _lifetime.ApplicationStopping.IsCancellationRequested)
                    return false;

                if (mode != PhotoSyncMode.Quick && mode != PhotoSyncMode.Full)
                    return false;

                var lease = _operationGuard.TryAcquire(mode == PhotoSyncMode.Quick ? "QuickSync" : "FullSync");

                if (lease == null)
                    return false;

                try
                {
                    _cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.ApplicationStopping);

                    _status = new PhotoSyncStatus
                    {
                        IsRunning = true,
                        Status = "Running",
                        Mode = mode.ToString(),
                        StartedAt = DateTime.UtcNow
                    };

                    var token = _cancellation.Token;

                    _ = Task.Run(async () =>
                    {
                        using (lease)
                        {
                            await RunSyncAsync(mode, token);
                        }
                    });

                    return true;
                }
                catch
                {
                    _cancellation?.Dispose();
                    _cancellation = null;
                    _status.IsRunning = false;
                    _status.Status = "Failed";

                    lease.Dispose();

                    throw;
                }
            }
        }

        public bool Cancel()
        {
            lock (_lock)
            {
                if (!_status.IsRunning || _cancellation == null)
                    return false;

                _cancellation.Cancel();

                return true;
            }
        }

        public PhotoSyncStatus GetStatus()
        {
            var state = _pendingRepository.GetSyncState();
            var pendingCount = _pendingRepository.GetCount();

            lock (_lock)
            {
                return new PhotoSyncStatus
                {
                    IsRunning = _status.IsRunning,
                    Status = _status.Status,
                    Mode = _status.Mode,
                    StartedAt = _status.StartedAt,
                    FinishedAt = _status.FinishedAt,
                    TotalChanges = _status.TotalChanges,
                    ProcessedChanges = _status.ProcessedChanges,
                    AddedPhotos = _status.AddedPhotos,
                    UpdatedPhotos = _status.UpdatedPhotos,
                    DeletedPhotos = _status.DeletedPhotos,
                    SkippedPhotos = _status.SkippedPhotos,
                    FailedPhotos = _status.FailedPhotos,
                    GeneratedThumbnails = _status.GeneratedThumbnails,
                    GeneratedPreviews = _status.GeneratedPreviews,
                    DeletedCacheFiles = _status.DeletedCacheFiles,
                    CacheScanStatus = _status.CacheScanStatus,
                    CacheScanError = _status.CacheScanError,
                    OrphanedCacheFiles = _status.OrphanedCacheFiles,
                    OrphanedCacheBytes = _status.OrphanedCacheBytes,
                    PendingChanges = pendingCount,
                    RequiresFullScan = state.RequiresFullScan,
                    FullScanReason = state.FullScanReason,
                    LastSyncAt = state.LastSyncAt,
                    LastFullScanAt = state.LastFullScanAt,
                    CurrentFile = _status.CurrentFile,
                    Error = _status.Error
                };
            }
        }

        private async Task RunSyncAsync(PhotoSyncMode mode, CancellationToken token)
        {
            try
            {
                token.ThrowIfCancellationRequested();

                var config = _nasConfigService.GetPhotoConfig();

                if (!config.Enabled)
                    throw new InvalidOperationException("Photo library is disabled.");

                if (mode == PhotoSyncMode.Quick)
                {
                    await RunQuickSyncAsync(config, token);
                }
                else if (mode == PhotoSyncMode.Full)
                {
                    await RunFullSyncAsync(config, token);
                }
                else
                {
                    throw new ArgumentOutOfRangeException(nameof(mode));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Finish("Cancelled");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Photo synchronization failed.");

                Finish("Failed", ex.Message);
            }
        }

        private async Task RunQuickSyncAsync(PhotoLibraryConfig config, CancellationToken token)
        {
            await _watcherService.FlushPendingChangesAsync(token);

            var state = _pendingRepository.GetSyncState();

            if (state.RequiresFullScan)
            {
                Finish("FullScanRequired", state.FullScanReason);
                return;
            }

            var changes = _pendingRepository.GetPendingChanges(10000);

            lock (_lock)
            {
                _status.TotalChanges = changes.Count;
            }

            if (changes.Count == 0)
            {
                token.ThrowIfCancellationRequested();
                await CompleteQuickSyncAsync(state.FullScanVersion, token);
                return;
            }

            var storage = await _storageGuard.ResolvePathAsync(config.StorageUuid, config.RelativePath, token);

            if (!storage.IsAvailable || storage.ResolvedPath == null)
                throw new InvalidOperationException(storage.ErrorMessage ?? "Photo storage is unavailable.");

            if (!string.Equals(Path.GetFullPath(storage.ResolvedPath), _legacyRootPath, StringComparison.Ordinal))
                throw new InvalidOperationException("Photo storage path does not match the configured photo services.");

            int missingCount = 0;
            foreach (var change in changes)
            {
                token.ThrowIfCancellationRequested();
                if (!ContentTypes.ContainsKey(Path.GetExtension(change.RelativePath)))
                    continue;

                var path = ResolvePhotoPath(storage.ResolvedPath!, change.RelativePath);
                if (ReadFileInfo(path) == null && _repository.GetByRelativePath(change.RelativePath) != null)
                    missingCount++;

                if (missingCount > MaximumAutomaticDeletions)
                {
                    _pendingRepository.RequireFullScan("Mass deletion detected during quick synchronization.");
                    Finish("DeletionLimitExceeded", "Automatic deletion limit exceeded.");
                    return;
                }
            }

            foreach (var change in changes)
            {
                token.ThrowIfCancellationRequested();

                await ValidateStorageAsync(storage, config, token);

                var currentState = _pendingRepository.GetSyncState();

                if (currentState.RequiresFullScan || currentState.FullScanVersion != state.FullScanVersion)
                {
                    Finish("FullScanRequired", currentState.FullScanReason);
                    return;
                }

                lock (_lock)
                {
                    _status.CurrentFile = change.RelativePath;
                }

                try
                {
                    await ProcessChangeAsync(change, storage, config, token);

                    token.ThrowIfCancellationRequested();

                    _pendingRepository.Delete(change.RelativePath, change.Version);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to synchronize photo: {RelativePath}", change.RelativePath);

                    lock (_lock)
                    {
                        _status.FailedPhotos++;
                    }
                }
                finally
                {
                    lock (_lock)
                    {
                        _status.ProcessedChanges++;
                    }
                }
            }

            await ValidateStorageAsync(storage, config, token);

            token.ThrowIfCancellationRequested();

            long failedPhotos;

            lock (_lock)
            {
                failedPhotos = _status.FailedPhotos;
            }

            if (failedPhotos > 0 || _pendingRepository.GetCount() > 0)
            {
                Finish("Partial");
                return;
            }

            await CompleteQuickSyncAsync(state.FullScanVersion, token);
        }

        private async Task RunFullSyncAsync(PhotoLibraryConfig config, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            await _watcherService.FlushPendingChangesAsync(token);

            _pendingRepository.RequireFullScan("Full synchronization in progress.");

            var state = _pendingRepository.GetSyncState();
            var pendingChanges = _pendingRepository.GetPendingChanges(10000);

            var storage = await _storageGuard.ResolvePathAsync(config.StorageUuid, config.RelativePath, token);

            if (!storage.IsAvailable || storage.ResolvedPath == null)
                throw new InvalidOperationException(storage.ErrorMessage ?? "Photo storage is unavailable.");

            var rootPath = storage.ResolvedPath;

            if (!string.Equals(Path.GetFullPath(rootPath), _legacyRootPath, StringComparison.Ordinal))
                throw new InvalidOperationException("Photo storage path does not match the configured photo services.");

            SetSyncPhase("Scanning");

            var indexedPhotos = LoadIndexedPhotos(token);
            var discoveredPaths = new HashSet<string>(StringComparer.Ordinal);
            var reservedIds = new HashSet<string>(StringComparer.Ordinal);
            var batch = new List<PhotoEntity>(FullScanBatchSize);

            var enumerationOptions = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            long scannedFiles = 0;
            long batchAdded = 0;
            long batchUpdated = 0;

            foreach (var filePath in Directory.EnumerateFiles(rootPath, "*", enumerationOptions))
            {
                token.ThrowIfCancellationRequested();

                scannedFiles++;

                if (scannedFiles % StorageValidationInterval == 0)
                {
                    await ValidateStorageAsync(storage, config, token);
                    EnsureFullScanVersion(state.FullScanVersion);
                }

                if (!ContentTypes.TryGetValue(Path.GetExtension(filePath), out var contentType))
                    continue;

                var relativePath = Path.GetRelativePath(rootPath, filePath).Replace('\\', '/');

                SetCurrentFile(relativePath);

                var safePath = ResolvePhotoPath(rootPath, relativePath);
                var fileInfo = ReadFileInfo(safePath);

                if (fileInfo == null)
                    throw new IOException($"Photo disappeared during full scan: {relativePath}");

                if (!discoveredPaths.Add(relativePath))
                    throw new IOException($"Duplicate photo path: {relativePath}");

                indexedPhotos.TryGetValue(relativePath, out var existing);

                var sizeBytes = fileInfo.Length;
                var lastModified = fileInfo.LastWriteTimeUtc;

                if (existing != null &&
                    existing.SizeBytes == sizeBytes &&
                    existing.LastModified == lastModified)
                {
                    lock (_lock)
                    {
                        _status.TotalChanges++;
                        _status.ProcessedChanges++;
                        _status.SkippedPhotos++;
                    }

                    continue;
                }

                var id = existing?.Id ?? GenerateFullScanId(config, relativePath, reservedIds);

                var photo = new PhotoEntity
                {
                    Id = id,
                    FileName = Path.GetFileName(filePath),
                    RelativePath = relativePath,
                    ContentType = contentType,
                    SizeBytes = sizeBytes,
                    Width = null,
                    Height = null,
                    TakenAt = lastModified,
                    LastModified = lastModified,
                    IndexedAt = DateTime.UtcNow,
                    ThumbnailPath = null,
                    PreviewPath = null,
                    PreviewLastAccessedAt = null
                };

                batch.Add(photo);

                if (existing == null)
                    batchAdded++;
                else
                    batchUpdated++;

                if (batch.Count >= FullScanBatchSize)
                {
                    await SaveFullScanBatchAsync(batch, batchAdded, batchUpdated, storage, config, state.FullScanVersion, token);

                    batchAdded = 0;
                    batchUpdated = 0;
                }
            }

            await SaveFullScanBatchAsync(batch, batchAdded, batchUpdated, storage, config, state.FullScanVersion, token);

            await ValidateStorageAsync(storage, config, token);

            EnsureFullScanVersion(state.FullScanVersion);

            SetSyncPhase("CheckingDeletions");

            var missingPhotos = indexedPhotos.Values
                .Where(photo => !discoveredPaths.Contains(photo.RelativePath))
                .ToList();

            if (discoveredPaths.Count == 0 && indexedPhotos.Count > 0)
            {
                _pendingRepository.RequireFullScan("Photo library appears to be empty.");

                throw new InvalidOperationException("Deletion blocked because the photo library appears to be empty.");
            }

            if (missingPhotos.Count > MaximumAutomaticDeletions)
            {
                _pendingRepository.RequireFullScan($"Mass deletion detected: {missingPhotos.Count} photos.");

                Finish("DeletionLimitExceeded", $"Automatic deletion blocked for {missingPhotos.Count} photos.");

                return;
            }

            foreach (var photo in missingPhotos)
            {
                token.ThrowIfCancellationRequested();

                await ValidateStorageAsync(storage, config, token);

                EnsureFullScanVersion(state.FullScanVersion);

                SetCurrentFile(photo.RelativePath);

                var fullPath = ResolvePhotoPath(rootPath, photo.RelativePath);

                if (ReadFileInfo(fullPath) != null)
                    throw new IOException($"Missing photo reappeared during full scan: {photo.RelativePath}");
            }

            SetSyncPhase("Deleting");

            foreach (var photo in missingPhotos)
            {
                token.ThrowIfCancellationRequested();

                await ValidateStorageAsync(storage, config, token);

                EnsureFullScanVersion(state.FullScanVersion);

                SetCurrentFile(photo.RelativePath);

                var fullPath = ResolvePhotoPath(rootPath, photo.RelativePath);

                if (ReadFileInfo(fullPath) != null)
                    throw new IOException($"Photo reappeared before deletion: {photo.RelativePath}");

                if (_repository.Delete(photo.Id))
                {
                    lock (_lock)
                    {
                        _status.TotalChanges++;
                        _status.ProcessedChanges++;
                        _status.DeletedPhotos++;
                    }
                }
            }

            SetSyncPhase("GeneratingCache");

            await GenerateFullScanCacheAsync(storage, config, state.FullScanVersion, token);

            await ValidateStorageAsync(storage, config, token);

            EnsureFullScanVersion(state.FullScanVersion);

            token.ThrowIfCancellationRequested();

            long failedPhotos;

            lock (_lock)
            {
                failedPhotos = _status.FailedPhotos;
            }

            if (failedPhotos > 0)
            {
                Finish("Partial", "Some photos could not be processed.");
                return;
            }

            await _watcherService.FlushPendingChangesAsync(token);

            EnsureFullScanVersion(state.FullScanVersion);

            token.ThrowIfCancellationRequested();

            foreach (var change in pendingChanges)
            {
                token.ThrowIfCancellationRequested();

                _pendingRepository.Delete(change.RelativePath, change.Version);
            }

            token.ThrowIfCancellationRequested();

            if (!_pendingRepository.CompleteFullScan(state.FullScanVersion))
            {
                var currentState = _pendingRepository.GetSyncState();

                Finish("FullScanRequired", currentState.FullScanReason);

                return;
            }

            await FinishSuccessfulSyncAsync(token);
        }

        private async Task SaveFullScanBatchAsync(List<PhotoEntity> batch, long added, long updated, StorageGuardResult storage, PhotoLibraryConfig config, long expectedVersion, CancellationToken token)
        {
            if (batch.Count == 0)
                return;

            token.ThrowIfCancellationRequested();

            await ValidateStorageAsync(storage, config, token);

            EnsureFullScanVersion(expectedVersion);

            _repository.UpsertMany(batch);

            lock (_lock)
            {
                _status.TotalChanges += batch.Count;
                _status.ProcessedChanges += batch.Count;
                _status.AddedPhotos += added;
                _status.UpdatedPhotos += updated;
            }

            batch.Clear();
        }

        private Dictionary<string, PhotoEntity> LoadIndexedPhotos(CancellationToken token)
        {
            var photos = new Dictionary<string, PhotoEntity>(StringComparer.Ordinal);
            string? afterId = null;

            while (true)
            {
                token.ThrowIfCancellationRequested();

                var batch = _repository.GetThumbnailBatch(afterId, FullScanBatchSize);

                if (batch.Count == 0)
                    break;

                foreach (var photo in batch)
                {
                    token.ThrowIfCancellationRequested();

                    photos.Add(photo.RelativePath, photo);
                }

                afterId = batch[^1].Id;
            }

            return photos;
        }

        private async Task ProcessChangeAsync(PhotoPendingChange change, StorageGuardResult storage, PhotoLibraryConfig config, CancellationToken token)
        {
            var relativePath = change.RelativePath;

            if (!ContentTypes.TryGetValue(Path.GetExtension(relativePath), out var contentType))
                return;

            var fullPath = ResolvePhotoPath(storage.ResolvedPath!, relativePath);
            var existing = _repository.GetByRelativePath(relativePath);

            var fileInfo = ReadFileInfo(fullPath);

            if (fileInfo == null)
            {
                if (existing == null)
                {
                    lock (_lock)
                    {
                        _status.SkippedPhotos++;
                    }

                    return;
                }

                await ValidateStorageAsync(storage, config, token);

                token.ThrowIfCancellationRequested();

                if (ReadFileInfo(fullPath) != null)
                    throw new IOException("Photo reappeared during synchronization.");

                lock (_lock)
                {
                    if (_status.DeletedPhotos >= MaximumAutomaticDeletions)
                    {
                        _pendingRepository.RequireFullScan("Automatic deletion limit reached during quick synchronization.");
                        throw new InvalidOperationException("Automatic deletion limit reached.");
                    }
                }

                if (_repository.Delete(existing.Id))
                {
                    lock (_lock)
                    {
                        _status.DeletedPhotos++;
                    }
                }

                return;
            }

            var sizeBytes = fileInfo.Length;
            var lastModified = fileInfo.LastWriteTimeUtc;

            bool metadataChanged = existing == null || existing.SizeBytes != sizeBytes || existing.LastModified != lastModified;

            if (metadataChanged)
            {
                var id = existing?.Id ?? GenerateUniqueId(config.StorageUuid, config.RelativePath, relativePath);

                var photo = new PhotoEntity
                {
                    Id = id,
                    FileName = Path.GetFileName(fullPath),
                    RelativePath = relativePath,
                    ContentType = contentType,
                    SizeBytes = sizeBytes,
                    Width = null,
                    Height = null,
                    TakenAt = lastModified,
                    LastModified = lastModified,
                    IndexedAt = DateTime.UtcNow,
                    ThumbnailPath = null,
                    PreviewPath = null,
                    PreviewLastAccessedAt = null
                };

                await ValidateStorageAsync(storage, config, token);

                var currentFile = ReadFileInfo(fullPath);

                if (currentFile == null || currentFile.Length != sizeBytes || currentFile.LastWriteTimeUtc != lastModified)
                    throw new IOException("Photo changed during synchronization.");

                token.ThrowIfCancellationRequested();

                _repository.Upsert(photo);

                lock (_lock)
                {
                    if (existing == null)
                        _status.AddedPhotos++;
                    else
                        _status.UpdatedPhotos++;
                }
            }
            else
            {
                lock (_lock)
                {
                    _status.SkippedPhotos++;
                }
            }

            var indexedPhoto = _repository.GetByRelativePath(relativePath);

            if (indexedPhoto == null)
                throw new InvalidOperationException("Indexed photo could not be loaded.");

            await GenerateCacheAsync(indexedPhoto, storage, config, token);
        }

        private async Task GenerateCacheAsync(PhotoEntity photo, StorageGuardResult storage, PhotoLibraryConfig config, CancellationToken token)
        {
            if (config.GenerateThumbnailsOnSync)
            {
                await ValidateStorageAsync(storage, config, token);

                var thumbnail = await _thumbnailService.GetThumbnailAsync(photo.Id, token);

                if (string.IsNullOrWhiteSpace(thumbnail))
                    throw new IOException("Thumbnail generation failed.");

                if (string.IsNullOrWhiteSpace(photo.ThumbnailPath))
                {
                    lock (_lock)
                    {
                        _status.GeneratedThumbnails++;
                    }
                }
            }

            if (config.GeneratePreviewsOnSync)
            {
                await ValidateStorageAsync(storage, config, token);

                var preview = await _previewService.GetPreviewAsync(photo.Id, token);

                if (string.IsNullOrWhiteSpace(preview))
                    throw new IOException("Preview generation failed.");

                if (string.IsNullOrWhiteSpace(photo.PreviewPath))
                {
                    lock (_lock)
                    {
                        _status.GeneratedPreviews++;
                    }
                }
            }
        }

        private async Task ValidateStorageAsync(StorageGuardResult original, PhotoLibraryConfig config, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            var currentConfig = _nasConfigService.GetPhotoConfig();

            if (!currentConfig.Enabled ||
                !string.Equals(currentConfig.StorageUuid, config.StorageUuid, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(currentConfig.RelativePath, config.RelativePath, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Photo library configuration changed during synchronization.");
            }

            var current = await _storageGuard.ResolvePathAsync(config.StorageUuid, config.RelativePath, token);

            if (!current.IsAvailable ||
                !string.Equals(current.Device, original.Device, StringComparison.Ordinal) ||
                !string.Equals(current.MountPath, original.MountPath, StringComparison.Ordinal) ||
                !string.Equals(current.ResolvedPath, original.ResolvedPath, StringComparison.Ordinal))
            {
                _pendingRepository.RequireFullScan("Photo storage changed during synchronization.");

                throw new InvalidOperationException("Photo storage is no longer available or has changed.");
            }
        }

        private static string ResolvePhotoPath(string rootPath, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath) ||
                Path.IsPathRooted(relativePath) ||
                relativePath.Contains('\\') ||
                relativePath.Contains(':') ||
                relativePath.Contains('\0'))
            {
                throw new InvalidOperationException("Invalid photo relative path.");
            }

            var segments = relativePath.Split('/');

            if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment == "." || segment == ".."))
                throw new InvalidOperationException("Invalid photo path segment.");

            var root = Path.GetFullPath(rootPath);
            var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
            var rootPrefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;

            if (!fullPath.StartsWith(rootPrefix, StringComparison.Ordinal))
                throw new InvalidOperationException("Photo path is outside the configured library.");

            var currentPath = root;

            foreach (var segment in segments)
            {
                currentPath = Path.Combine(currentPath, segment);

                try
                {
                    var attributes = File.GetAttributes(currentPath);

                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException("Symbolic links are not supported.");
                }
                catch (FileNotFoundException)
                {
                    break;
                }
                catch (DirectoryNotFoundException)
                {
                    break;
                }
            }

            return fullPath;
        }

        private static FileInfo? ReadFileInfo(string fullPath)
        {
            try
            {
                var attributes = File.GetAttributes(fullPath);

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Symbolic links are not supported.");

                if ((attributes & FileAttributes.Directory) != 0)
                    throw new InvalidOperationException("Photo path points to a directory.");

                var fileInfo = new FileInfo(fullPath);

                _ = fileInfo.Length;

                return fileInfo;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
        }

        private string GenerateUniqueId(string storageUuid, string rootPath, string relativePath)
        {
            var normalizedUuid = storageUuid.Trim().ToLowerInvariant();
            var normalizedRoot = rootPath.Replace('\\', '/').Trim('/');
            var normalizedPath = relativePath.Replace('\\', '/');

            var source = $"photo:v2\0{normalizedUuid}\0{normalizedRoot}\0{normalizedPath}";
            var id = Hash(source);

            while (_repository.GetById(id) != null)
            {
                id = Hash($"{source}\0{Guid.NewGuid():N}");
            }

            return id;
        }

        private static string Hash(string value)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
        }

        private async Task CompleteQuickSyncAsync(long expectedVersion, CancellationToken token)
        {
            await _watcherService.FlushPendingChangesAsync(token);

            token.ThrowIfCancellationRequested();

            var state = _pendingRepository.GetSyncState();

            if (state.RequiresFullScan || state.FullScanVersion != expectedVersion)
            {
                Finish("FullScanRequired", state.FullScanReason);
                return;
            }

            if (_pendingRepository.GetCount() > 0)
            {
                Finish("Partial");
                return;
            }

            if (_pendingRepository.CompleteQuickSync(expectedVersion))
            {
                await FinishSuccessfulSyncAsync(token);
            }
            else
            {
                state = _pendingRepository.GetSyncState();

                Finish("FullScanRequired", state.FullScanReason);
            }
        }


        private async Task FinishSuccessfulSyncAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            await _watcherService.FlushPendingChangesAsync(token);

            if (_pendingRepository.GetCount() > 0)
            {
                Finish("Partial");
                return;
            }

            if (_pendingRepository.GetSyncState().RequiresFullScan)
            {
                Finish("FullScanRequired", _pendingRepository.GetSyncState().FullScanReason);
                return;
            }

            SetSyncPhase("ScanningCache");

            lock (_lock)
                _status.CacheScanStatus = "Running";

            try
            {
                var result = await _cacheCleanupService.ScanDuringSyncAsync(token);

                lock (_lock)
                {
                    _status.OrphanedCacheFiles = result.OrphanedFiles;
                    _status.OrphanedCacheBytes = result.OrphanedBytes;
                    _status.CacheScanStatus = result.FailedFiles == 0 ? "Completed" : "Partial";
                    _status.CacheScanError = result.FailedFiles == 0 ? null : $"{result.FailedFiles} cache files could not be scanned.";
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                lock (_lock)
                    _status.CacheScanStatus = "Cancelled";

                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Cache scan failed after successful photo synchronization.");

                lock (_lock)
                {
                    _status.CacheScanStatus = "Failed";
                    _status.CacheScanError = ex.Message;
                }
            }

            token.ThrowIfCancellationRequested();

            await _watcherService.FlushPendingChangesAsync(token);

            var state = _pendingRepository.GetSyncState();

            if (state.RequiresFullScan)
            {
                Finish("FullScanRequired", state.FullScanReason);
                return;
            }

            Finish(_pendingRepository.GetCount() == 0 ? "Completed" : "Partial");
        }

        private string GenerateFullScanId(PhotoLibraryConfig config, string relativePath, HashSet<string> reservedIds)
        {
            var normalizedUuid = config.StorageUuid.Trim().ToLowerInvariant();
            var normalizedRoot = config.RelativePath.Replace('\\', '/').Trim('/');
            var normalizedPath = relativePath.Replace('\\', '/');
            var source = $"photo:v2\0{normalizedUuid}\0{normalizedRoot}\0{normalizedPath}";
            var id = Hash(source);

            while (reservedIds.Contains(id) || _repository.GetById(id) != null)
                id = Hash($"{source}\0{Guid.NewGuid():N}");

            reservedIds.Add(id);
            return id;
        }

        private async Task GenerateFullScanCacheAsync(StorageGuardResult storage, PhotoLibraryConfig config, long expectedVersion, CancellationToken token)
        {
            if (!config.GenerateThumbnailsOnSync && !config.GeneratePreviewsOnSync)
                return;

            string? afterId = null;
            var nextStorageValidation = DateTime.MinValue;

            while (true)
            {
                token.ThrowIfCancellationRequested();
                await ValidateStorageAsync(storage, config, token);
                EnsureFullScanVersion(expectedVersion);

                var batch = _repository.GetThumbnailBatch(afterId, FullScanBatchSize);
                if (batch.Count == 0)
                    break;

                foreach (var photo in batch)
                {
                    token.ThrowIfCancellationRequested();
                    if (DateTime.UtcNow >= nextStorageValidation)
                    {
                        await ValidateStorageAsync(storage, config, token);
                        EnsureFullScanVersion(expectedVersion);
                        nextStorageValidation = DateTime.UtcNow.AddSeconds(10);
                    }

                    SetCurrentFile(photo.RelativePath);
                    try
                    {
                        if (config.GenerateThumbnailsOnSync)
                        {
                            var thumbnail = await _thumbnailService.GetThumbnailAsync(photo.Id, token);
                            if (string.IsNullOrWhiteSpace(thumbnail))
                                throw new IOException("Thumbnail generation failed.");

                            if (string.IsNullOrWhiteSpace(photo.ThumbnailPath))
                            {
                                lock (_lock)
                                    _status.GeneratedThumbnails++;
                            }
                        }

                        if (config.GeneratePreviewsOnSync)
                        {
                            var preview = await _previewService.GetPreviewAsync(photo.Id, token);
                            if (string.IsNullOrWhiteSpace(preview))
                                throw new IOException("Preview generation failed.");

                            if (string.IsNullOrWhiteSpace(photo.PreviewPath))
                            {
                                lock (_lock)
                                    _status.GeneratedPreviews++;
                            }
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to generate photo cache: {RelativePath}", photo.RelativePath);
                        lock (_lock)
                            _status.FailedPhotos++;
                    }
                }

                afterId = batch[^1].Id;
            }
        }

        private void EnsureFullScanVersion(long expectedVersion)
        {
            var state = _pendingRepository.GetSyncState();
            if (state.FullScanVersion != expectedVersion)
                throw new InvalidOperationException("A new full scan was requested during synchronization.");
        }

        private void SetSyncPhase(string phase)
        {
            lock (_lock)
            {
                _status.Status = phase;
                _status.CurrentFile = null;
            }
        }

        private void SetCurrentFile(string relativePath)
        {
            lock (_lock)
                _status.CurrentFile = relativePath;
        }

        private void Finish(string status, string? error = null)
        {
            lock (_lock)
            {
                _status.IsRunning = false;
                _status.Status = status;
                _status.FinishedAt = DateTime.UtcNow;
                _status.CurrentFile = null;
                _status.Error = error;

                _cancellation?.Dispose();
                _cancellation = null;
            }
        }
    }
}