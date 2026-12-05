using System.Security.Cryptography;
using System.Text;
using pi_admin_api.Models.Photos;
using pi_admin_api.Models.Storage;
using pi_admin_api.Repositories.Interfaces;
using pi_admin_api.Services.Interfaces;
using Microsoft.Extensions.Options;

namespace pi_admin_api.Services
{
    public class PhotoIndexService : IPhotoIndexService
    {
        private const int BatchSize = 1000;
        private const int StorageValidationInterval = 1000;
        private readonly string _legacyRootPath;

        private readonly IPhotoRepository _repository;
        private readonly IStorageGuard _storageGuard;
        private readonly INasConfigService _nasConfigService;
        private readonly ILogger<PhotoIndexService> _logger;
        private readonly IHostApplicationLifetime _lifetime;

        private readonly object _lock = new();
        private CancellationTokenSource? _cancellation;
        private PhotoIndexStatus _status = new();

        private readonly IPhotoOperationGuard _operationGuard;

        private static readonly Dictionary<string, string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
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

        public PhotoIndexService(IPhotoRepository repository, IStorageGuard storageGuard, INasConfigService nasConfigService, ILogger<PhotoIndexService> logger, IHostApplicationLifetime lifetime, IPhotoOperationGuard operationGuard, IOptions<PhotoOptions> options)
        {
            _repository = repository;
            _storageGuard = storageGuard;
            _nasConfigService = nasConfigService;
            _logger = logger;
            _lifetime = lifetime;
            _operationGuard = operationGuard;
            _legacyRootPath = Path.GetFullPath(options.Value.RootPath);
        }

        public bool Start()
        {
            lock (_lock)
            {
                if (_status.IsRunning || _lifetime.ApplicationStopping.IsCancellationRequested)
                    return false;

                var lease = _operationGuard.TryAcquire("Index");

                if (lease == null)
                    return false;

                try
                {
                    _cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.ApplicationStopping);

                    _status = new PhotoIndexStatus
                    {
                        IsRunning = true,
                        Status = "Running",
                        StartedAt = DateTime.UtcNow
                    };

                    var token = _cancellation.Token;

                    _ = Task.Run(async () =>
                    {
                        using (lease)
                        {
                            await RunIndexAsync(token);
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

                _status.Status = "Cancelling";
                _cancellation.Cancel();

                return true;
            }
        }

        public PhotoIndexStatus GetStatus()
        {
            lock (_lock)
            {
                return new PhotoIndexStatus
                {
                    IsRunning = _status.IsRunning,
                    Status = _status.Status,
                    StartedAt = _status.StartedAt,
                    FinishedAt = _status.FinishedAt,
                    ScannedFiles = _status.ScannedFiles,
                    FoundPhotos = _status.FoundPhotos,
                    AddedPhotos = _status.AddedPhotos,
                    UpdatedPhotos = _status.UpdatedPhotos,
                    SkippedPhotos = _status.SkippedPhotos,
                    FailedPhotos = _status.FailedPhotos,
                    CurrentFile = _status.CurrentFile,
                    Error = _status.Error
                };
            }
        }

        private async Task RunIndexAsync(CancellationToken token)
        {
            try
            {
                var config = _nasConfigService.GetPhotoConfig();

                if (!config.Enabled)
                    throw new InvalidOperationException("Photo library is disabled.");

                var storage = await _storageGuard.ResolvePathAsync(config.StorageUuid, config.RelativePath, token);

                if (!storage.IsAvailable || storage.ResolvedPath == null)
                    throw new InvalidOperationException(storage.ErrorMessage ?? "Photo storage is unavailable.");

                var rootPath = storage.ResolvedPath;

                if (!string.Equals(Path.GetFullPath(rootPath), _legacyRootPath, StringComparison.Ordinal))
                    throw new InvalidOperationException("Photo storage path does not match the configured photo services.");

                EnsureNoNestedMounts(rootPath);

                _logger.LogInformation("Photo indexing started: {RootPath}, UUID: {Uuid}", rootPath, storage.StorageUuid);

                var batch = new List<PhotoEntity>(BatchSize);
                var batchIds = new HashSet<string>(StringComparer.Ordinal);

                long batchAdded = 0;
                long batchUpdated = 0;

                var enumerationOptions = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = false,
                    AttributesToSkip = FileAttributes.ReparsePoint
                };

                var files = Directory.EnumerateFiles(rootPath, "*", enumerationOptions);

                long scannedFiles = 0;

                foreach (var filePath in files)
                {
                    token.ThrowIfCancellationRequested();

                    scannedFiles++;

                    if (scannedFiles % StorageValidationInterval == 0)
                    {
                        await ValidateStorageAsync(storage, config.RelativePath, token);
                        EnsureNoNestedMounts(rootPath);
                    }

                    lock (_lock)
                    {
                        _status.ScannedFiles++;
                    }

                    var extension = Path.GetExtension(filePath);

                    if (!SupportedExtensions.TryGetValue(extension, out var contentType))
                        continue;

                    var relativePath = Path.GetRelativePath(rootPath, filePath).Replace('\\', '/');

                    lock (_lock)
                    {
                        _status.FoundPhotos++;
                        _status.CurrentFile = relativePath;
                    }

                    FileInfo fileInfo;
                    long sizeBytes;
                    DateTime lastModified;

                    try
                    {
                        fileInfo = new FileInfo(filePath);

                        if ((fileInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;

                        sizeBytes = fileInfo.Length;
                        lastModified = fileInfo.LastWriteTimeUtc;
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        lock (_lock)
                        {
                            _status.FailedPhotos++;
                        }

                        _logger.LogWarning(ex, "Failed to read photo: {Path}", relativePath);

                        continue;
                    }

                    var existing = _repository.GetByRelativePath(relativePath);

                    if (existing != null && existing.LastModified == lastModified && existing.SizeBytes == sizeBytes)
                    {
                        lock (_lock)
                        {
                            _status.SkippedPhotos++;
                        }

                        continue;
                    }

                    var id = existing?.Id ?? GenerateUniqueId(storage.StorageUuid, config.RelativePath, relativePath, batchIds);

                    var photo = new PhotoEntity
                    {
                        Id = id,
                        FileName = fileInfo.Name,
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
                    batchIds.Add(id);

                    if (existing == null)
                        batchAdded++;
                    else
                        batchUpdated++;

                    if (batch.Count >= BatchSize)
                    {
                        await ValidateStorageAsync(storage, config.RelativePath, token);
                        EnsureNoNestedMounts(rootPath);

                        token.ThrowIfCancellationRequested();

                        SaveBatch(batch, batchAdded, batchUpdated);

                        batchIds.Clear();
                        batchAdded = 0;
                        batchUpdated = 0;
                    }
                }

                token.ThrowIfCancellationRequested();

                await ValidateStorageAsync(storage, config.RelativePath, token);
                EnsureNoNestedMounts(rootPath);

                token.ThrowIfCancellationRequested();

                if (batch.Count > 0)
                    SaveBatch(batch, batchAdded, batchUpdated);

                long failedPhotos;

                lock (_lock)
                {
                    failedPhotos = _status.FailedPhotos;
                }

                if (failedPhotos > 0)
                {
                    Finish("Partial", "Some photos could not be indexed.");

                    _logger.LogWarning("Photo indexing completed with {FailedPhotos} failed photos.", failedPhotos);
                }
                else
                {
                    Finish("Completed");

                    _logger.LogInformation("Photo indexing completed.");
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Finish("Cancelled");

                _logger.LogInformation("Photo indexing cancelled.");
            }
            catch (Exception ex)
            {
                Finish("Failed", ex.Message);

                _logger.LogError(ex, "Photo indexing failed.");
            }
        }

        private async Task ValidateStorageAsync(StorageGuardResult originalStorage, string relativePath, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            var config = _nasConfigService.GetPhotoConfig();

            if (!config.Enabled ||
                !string.Equals(config.StorageUuid, originalStorage.StorageUuid, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(config.RelativePath, relativePath, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Photo configuration changed during indexing.");
            }

            var currentStorage = await _storageGuard.ResolvePathAsync(originalStorage.StorageUuid, relativePath, token);

            if (!currentStorage.IsAvailable ||
                currentStorage.Device != originalStorage.Device ||
                currentStorage.MountPath != originalStorage.MountPath ||
                currentStorage.ResolvedPath != originalStorage.ResolvedPath)
            {
                throw new InvalidOperationException("Photo storage changed or became unavailable during indexing.");
            }
        }

        private static void EnsureNoNestedMounts(string rootPath)
        {
            if (!OperatingSystem.IsLinux())
                throw new PlatformNotSupportedException("Mount validation is only supported on Linux.");

            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
            var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;

            foreach (var line in File.ReadLines("/proc/self/mountinfo"))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

                if (fields.Length < 6)
                    throw new IOException("Invalid mount information.");

                var mountPath = DecodeMountPath(fields[4]);

                if (!Path.IsPathFullyQualified(mountPath))
                    throw new IOException("Invalid mount path.");

                mountPath = Path.GetFullPath(mountPath);

                if (mountPath.StartsWith(rootPrefix, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Nested mount detected inside photo library: {mountPath}");
            }
        }

        private static string DecodeMountPath(string value)
        {
            return value.Replace("\\040", " ").Replace("\\011", "\t").Replace("\\012", "\n").Replace("\\134", "\\");
        }
        private string GenerateUniqueId(string storageUuid, string rootRelativePath, string relativePath, HashSet<string> batchIds)
        {
            var normalizedUuid = storageUuid.ToLowerInvariant();
            var normalizedRoot = rootRelativePath.Replace('\\', '/').Trim('/');
            var normalizedPath = relativePath.Replace('\\', '/');

            var source = $"photo:v2\0{normalizedUuid}\0{normalizedRoot}\0{normalizedPath}";
            var id = GenerateHash(source);

            while (batchIds.Contains(id) || _repository.GetById(id) != null)
            {
                id = GenerateHash($"{source}\0{Guid.NewGuid():N}");
            }

            return id;
        }

        private static string GenerateHash(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            var hash = SHA256.HashData(bytes);

            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private void SaveBatch(List<PhotoEntity> batch, long added, long updated)
        {
            _repository.UpsertMany(batch);

            lock (_lock)
            {
                _status.AddedPhotos += added;
                _status.UpdatedPhotos += updated;
            }

            batch.Clear();
        }

        private void Finish(string status, string? error = null)
        {
            lock (_lock)
            {
                _status.Status = status;
                _status.IsRunning = false;
                _status.FinishedAt = DateTime.UtcNow;
                _status.CurrentFile = null;
                _status.Error = error;

                _cancellation?.Dispose();
                _cancellation = null;
            }
        }
    }
}