using Microsoft.Extensions.Options;
using pi_admin_api.Models.Photos;
using pi_admin_api.Repositories.Interfaces;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoThumbnailGenerationService : IPhotoThumbnailGenerationService
    {
        private readonly IPhotoRepository _repository;
        private readonly IPhotoThumbnailService _thumbnailService;
        private readonly PhotoOptions _options;
        private readonly ILogger<PhotoThumbnailGenerationService> _logger;
        private readonly IHostApplicationLifetime _applicationLifetime;
        private readonly IPhotoOperationGuard _operationGuard;
        private readonly IPhotoCacheStorageGuard _storageGuard;


        private readonly object _lock = new();

        private CancellationTokenSource? _cancellationTokenSource;

        private PhotoThumbnailGenerationStatus _status = new();

        public PhotoThumbnailGenerationService(IPhotoRepository repository, IPhotoThumbnailService thumbnailService, IOptions<PhotoOptions> options, ILogger<PhotoThumbnailGenerationService> logger, IHostApplicationLifetime applicationLifetime, IPhotoOperationGuard operationGuard, IPhotoCacheStorageGuard storageGuard)
        {
            _repository = repository;
            _thumbnailService = thumbnailService;
            _options = options.Value;
            _logger = logger;
            _applicationLifetime = applicationLifetime;
            _operationGuard = operationGuard;
            _storageGuard = storageGuard;
        }

        public bool Start(int? limit = null)
        {
            lock (_lock)
            {
                if (_status.IsRunning || _applicationLifetime.ApplicationStopping.IsCancellationRequested)
                    return false;

                if (limit.HasValue && limit.Value <= 0)
                    return false;

                var lease = _operationGuard.TryAcquire("ThumbnailGeneration");

                if (lease == null)
                    return false;

                try
                {
                    _cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(_applicationLifetime.ApplicationStopping);

                    _status = new PhotoThumbnailGenerationStatus
                    {
                        IsRunning = true,
                        Status = "Running",
                        StartedAt = DateTime.UtcNow
                    };

                    var token = _cancellationTokenSource.Token;

                    _ = Task.Run(async () =>
                    {
                        using (lease)
                        {
                            await RunGenerationAsync(limit, token);
                        }
                    });

                    return true;
                }
                catch
                {
                    _cancellationTokenSource?.Dispose();
                    _cancellationTokenSource = null;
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
                if (!_status.IsRunning || _cancellationTokenSource == null)
                {
                    return false;
                }

                _status.Status = "Cancelling";
                _cancellationTokenSource.Cancel();

                return true;
            }
        }

        public PhotoThumbnailGenerationStatus GetStatus()
        {
            lock (_lock)
            {
                var elapsed = _status.StartedAt.HasValue
                    ? ((_status.FinishedAt ?? DateTime.UtcNow) - _status.StartedAt.Value).TotalSeconds
                    : 0;

                var speed = elapsed > 0
                    ? _status.ProcessedPhotos / elapsed
                    : 0;

                var remaining = Math.Max(0, _status.TotalPhotos - _status.ProcessedPhotos);

                return new PhotoThumbnailGenerationStatus
                {
                    IsRunning = _status.IsRunning,
                    Status = _status.Status,
                    StartedAt = _status.StartedAt,
                    FinishedAt = _status.FinishedAt,
                    TotalPhotos = _status.TotalPhotos,
                    ProcessedPhotos = _status.ProcessedPhotos,
                    GeneratedPhotos = _status.GeneratedPhotos,
                    SkippedPhotos = _status.SkippedPhotos,
                    FailedPhotos = _status.FailedPhotos,
                    ProgressPercent = _status.TotalPhotos > 0
                        ? Math.Round(_status.ProcessedPhotos * 100.0 / _status.TotalPhotos, 2)
                        : 0,
                    PhotosPerSecond = Math.Round(speed, 2),
                    EstimatedRemainingSeconds = _status.IsRunning && speed > 0
                        ? Math.Round(remaining / speed, 2)
                        : null,
                    Error = _status.Error
                };
            }
        }

        private async Task RunGenerationAsync(int? limit, CancellationToken cancellationToken)
        {
            try
            {
                var totalPhotos = _repository.GetCount();

                if (limit.HasValue)
                {
                    totalPhotos = Math.Min(totalPhotos, limit.Value);
                }

                lock (_lock)
                {
                    _status.TotalPhotos = totalPhotos;
                }

                _logger.LogInformation("Thumbnail generation started. Total photos: {TotalPhotos}", totalPhotos);

                string? afterId = null;

                const int batchSize = 100;

                var remaining = totalPhotos;

                while (remaining > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var photos = _repository.GetThumbnailBatch(afterId, Math.Min(batchSize, remaining));

                    if (photos.Count == 0)
                    {
                        break;
                    }

                    foreach (var photo in photos)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        await ProcessPhotoAsync(photo, cancellationToken);
                    }

                    afterId = photos[^1].Id;
                    remaining -= photos.Count;
                }

                cancellationToken.ThrowIfCancellationRequested();

                Finish("Completed");

                _logger.LogInformation("Thumbnail generation completed.");
            }
            catch (OperationCanceledException)
            {
                Finish("Cancelled");

                _logger.LogInformation("Thumbnail generation cancelled.");
            }
            catch (Exception ex)
            {
                Finish("Failed", ex.Message);

                _logger.LogError(ex, "Thumbnail generation failed.");
            }
        }

        private async Task ProcessPhotoAsync(PhotoEntity photo, CancellationToken cancellationToken)
        {
            try
            {
                var cacheExists = ThumbnailExists(photo);

                var thumbnailPath = await _thumbnailService.GetThumbnailAsync(photo.Id, cancellationToken);

                lock (_lock)
                {
                    _status.ProcessedPhotos++;

                    if (thumbnailPath == null)
                    {
                        _status.FailedPhotos++;
                    }
                    else if (cacheExists)
                    {
                        _status.SkippedPhotos++;
                    }
                    else
                    {
                        _status.GeneratedPhotos++;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (IOException ex) when (ex.Message == "Insufficient free cache space.")
            {
                throw;
            }
            catch (Exception ex)
            {
                lock (_lock)
                {
                    _status.ProcessedPhotos++;
                    _status.FailedPhotos++;
                }

                _logger.LogWarning(ex, "Failed to process thumbnail: {PhotoId}", photo.Id);
            }
        }

        private bool ThumbnailExists(PhotoEntity photo)
        {
            _storageGuard.ValidateStorage();

            var version = $"{photo.LastModified.Ticks:x}-{photo.SizeBytes:x}-{_options.ThumbnailSize}-{_options.ThumbnailQuality}";
            var path = Path.Combine(_storageGuard.CacheRoot, "thumbnails", photo.Id[..2], $"{photo.Id}-{version}.jpg");

            if (!File.Exists(path))
                return false;

            _storageGuard.ValidateFile(path);

            return true;
        }

        private void Finish(string status, string? error = null)
        {
            lock (_lock)
            {
                _status.IsRunning = false;
                _status.Status = status;
                _status.FinishedAt = DateTime.UtcNow;
                _status.Error = error;

                _cancellationTokenSource?.Dispose();
                _cancellationTokenSource = null;
            }
        }
    }
}