using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using pi_admin_api.Models.Photos;
using pi_admin_api.Repositories.Interfaces;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoIndexService : IPhotoIndexService
    {
        private const int BatchSize = 1000;

        private readonly IPhotoRepository _repository;
        private readonly ILogger<PhotoIndexService> _logger;
        private readonly IHostApplicationLifetime _lifetime;

        private readonly string _rootPath;

        private readonly object _lock = new();

        private CancellationTokenSource? _cancellation;

        private PhotoIndexStatus _status = new();

        private static readonly Dictionary<string, string>
            SupportedExtensions = new(
                StringComparer.OrdinalIgnoreCase)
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

        public PhotoIndexService(
            IPhotoRepository repository,
            IOptions<PhotoOptions> options,
            ILogger<PhotoIndexService> logger,
            IHostApplicationLifetime lifetime)
        {
            _repository = repository;
            _logger = logger;
            _lifetime = lifetime;

            _rootPath = Path.GetFullPath(
                options.Value.RootPath);
        }

        public bool Start()
        {
            lock (_lock)
            {
                if (_status.IsRunning ||
                    _lifetime.ApplicationStopping
                        .IsCancellationRequested)
                {
                    return false;
                }

                _cancellation =
                    CancellationTokenSource
                        .CreateLinkedTokenSource(
                            _lifetime.ApplicationStopping);

                _status = new PhotoIndexStatus
                {
                    IsRunning = true,
                    Status = "Running",
                    StartedAt = DateTime.UtcNow
                };

                var token = _cancellation.Token;

                _ = Task.Run(() => RunIndex(token));

                return true;
            }
        }

        public bool Cancel()
        {
            lock (_lock)
            {
                if (!_status.IsRunning ||
                    _cancellation == null)
                {
                    return false;
                }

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

        private void RunIndex(CancellationToken token)
        {
            try
            {
                if (!Directory.Exists(_rootPath))
                {
                    throw new DirectoryNotFoundException(
                        $"Photo root not found: {_rootPath}");
                }

                _logger.LogInformation(
                    "Photo indexing started: {RootPath}",
                    _rootPath);

                var batch = new List<PhotoEntity>(
                    BatchSize);

                long batchAdded = 0;
                long batchUpdated = 0;

                var enumerationOptions =
                    new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = false,
                        AttributesToSkip =
                            FileAttributes.ReparsePoint
                    };

                var files = Directory.EnumerateFiles(
                    _rootPath,
                    "*",
                    enumerationOptions);

                foreach (var filePath in files)
                {
                    token.ThrowIfCancellationRequested();

                    lock (_lock)
                    {
                        _status.ScannedFiles++;
                    }

                    var extension =
                        Path.GetExtension(filePath);

                    if (!SupportedExtensions.TryGetValue(
                        extension,
                        out var contentType))
                    {
                        continue;
                    }

                    var relativePath = Path.GetRelativePath(
                        _rootPath,
                        filePath);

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

                        sizeBytes = fileInfo.Length;
                        lastModified =
                            fileInfo.LastWriteTimeUtc;
                    }
                    catch (Exception ex)
                        when (ex is IOException ||
                              ex is UnauthorizedAccessException)
                    {
                        lock (_lock)
                        {
                            _status.FailedPhotos++;
                        }

                        _logger.LogWarning(
                            ex,
                            "Failed to read photo: {Path}",
                            relativePath);

                        continue;
                    }

                    var id = GenerateId(relativePath);

                    var existing =
                        _repository.GetById(id);

                    if (existing != null &&
                        existing.LastModified == lastModified &&
                        existing.SizeBytes == sizeBytes)
                    {
                        lock (_lock)
                        {
                            _status.SkippedPhotos++;
                        }

                        continue;
                    }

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

                    if (existing == null)
                    {
                        batchAdded++;
                    }
                    else
                    {
                        batchUpdated++;
                    }

                    if (batch.Count >= BatchSize)
                    {
                        SaveBatch(
                            batch,
                            batchAdded,
                            batchUpdated);

                        batchAdded = 0;
                        batchUpdated = 0;
                    }
                }

                token.ThrowIfCancellationRequested();

                if (batch.Count > 0)
                {
                    SaveBatch(
                        batch,
                        batchAdded,
                        batchUpdated);
                }

                Finish("Completed");

                _logger.LogInformation(
                    "Photo indexing completed.");
            }
            catch (OperationCanceledException)
            {
                Finish("Cancelled");

                _logger.LogInformation(
                    "Photo indexing cancelled.");
            }
            catch (Exception ex)
            {
                Finish("Failed", ex.Message);

                _logger.LogError(
                    ex,
                    "Photo indexing failed.");
            }
        }

        private void SaveBatch(
            List<PhotoEntity> batch,
            long added,
            long updated)
        {
            _repository.UpsertMany(batch);

            lock (_lock)
            {
                _status.AddedPhotos += added;
                _status.UpdatedPhotos += updated;
            }

            batch.Clear();
        }

        private void Finish(
            string status,
            string? error = null)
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

        private static string GenerateId(
            string relativePath)
        {
            var normalizedPath =
                relativePath.Replace('\\', '/');

            var bytes = Encoding.UTF8.GetBytes(
                normalizedPath);

            var hash = SHA256.HashData(bytes);

            return Convert.ToHexString(hash)
                .ToLowerInvariant();
        }
    }
}