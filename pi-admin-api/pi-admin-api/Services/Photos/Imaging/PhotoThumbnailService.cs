using ImageMagick;
using Microsoft.Extensions.Options;
using pi_admin_api.Models.Photos;
using pi_admin_api.Repositories.Interfaces;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoThumbnailService : IPhotoThumbnailService
    {
        private readonly IPhotoRepository _repository;
        private readonly IPhotoService _photoService;
        private readonly IPhotoCacheGuard _cacheGuard;
        private readonly PhotoOptions _options;
        private readonly ILogger<PhotoThumbnailService> _logger;
        private readonly IPhotoPreviewCacheService _previewCacheService;
        private readonly IPhotoCacheStorageGuard _storageGuard;

        private readonly string _thumbnailRoot;
        private readonly SemaphoreSlim _processingSemaphore;

        private readonly SemaphoreSlim[] _photoLocks = Enumerable.Range(0, 256).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

        public PhotoThumbnailService(IPhotoRepository repository, IPhotoService photoService, IOptions<PhotoOptions> options, ILogger<PhotoThumbnailService> logger, IPhotoCacheGuard cacheGuard, IPhotoPreviewCacheService previewCacheService, IPhotoCacheStorageGuard storageGuard)
        {
            _repository = repository;
            _photoService = photoService;
            _cacheGuard = cacheGuard;
            _options = options.Value;
            _logger = logger;
            _previewCacheService = previewCacheService;
            _storageGuard = storageGuard;

            _thumbnailRoot = Path.Combine(_storageGuard.CacheRoot, "thumbnails");

            var maxParallel = Math.Clamp(_options.MaxParallelProcessing, 1, 4);

            _processingSemaphore = new SemaphoreSlim(maxParallel, maxParallel);
        }

        public async Task<string?> GetThumbnailAsync(string id, CancellationToken cancellationToken = default)
        {
            using var cacheLease = await _cacheGuard.AcquireAsync(cancellationToken);

            return await GetThumbnailCoreAsync(id, cancellationToken);
        }

        private async Task<string?> GetThumbnailCoreAsync(string id, CancellationToken cancellationToken)
        {
            if (!IsValidId(id))
                return null;

            _storageGuard.ValidateStorage();

            var lockIndex = Convert.ToInt32(id[..2], 16);
            var photoLock = _photoLocks[lockIndex];

            await photoLock.WaitAsync(cancellationToken);

            try
            {
                var photo = _repository.GetById(id);

                if (photo == null)
                    return null;

                var relativePath = GetThumbnailPath(photo);
                var fullPath = Path.Combine(_thumbnailRoot, relativePath);

                if (File.Exists(fullPath))
                {
                    _storageGuard.ValidateFile(fullPath);

                    if (!_repository.UpdateThumbnail(photo, relativePath))
                        return null;

                    return fullPath;
                }

                await _processingSemaphore.WaitAsync(cancellationToken);

                try
                {
                    return await Task.Run(() => GenerateThumbnailAsync(photo, relativePath, fullPath, cancellationToken), cancellationToken);
                }
                finally
                {
                    _processingSemaphore.Release();
                }
            }
            finally
            {
                photoLock.Release();
            }
        }

        public async Task<FileStream?> OpenThumbnailAsync(string id, CancellationToken cancellationToken = default)
        {
            using var cacheLease = await _cacheGuard.AcquireAsync(cancellationToken);

            var path = await GetThumbnailCoreAsync(id, cancellationToken);

            if (path == null)
                return null;

            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                _storageGuard.ValidateFile(path);

                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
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

        private async Task<string?> GenerateThumbnailAsync(PhotoEntity photo, string relativePath, string fullPath, CancellationToken cancellationToken)
        {
            string? tempPath = null;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                _storageGuard.ValidateStorage();

                if (!_previewCacheService.EnsureThumbnailCapacity(0, cancellationToken))
                    throw new IOException("Insufficient free cache space.");

                using var source = await _photoService.OpenPhotoAsync(photo.Id, cancellationToken);

                if (source == null)
                    return null;

                var settings = new MagickReadSettings
                {
                    FrameIndex = 0,
                    FrameCount = 1
                };

                using var image = new MagickImage(source, settings);

                image.AutoOrient();

                var size = (uint)Math.Clamp(_options.ThumbnailSize, 64, 1024);

                image.ColorSpace = ColorSpace.sRGB;
                image.BackgroundColor = MagickColors.White;
                image.Alpha(AlphaAction.Remove);

                image.Resize(new MagickGeometry(size, size) { FillArea = true });
                image.Crop(size, size, Gravity.Center);
                image.ResetPage();
                image.Strip();

                image.Format = MagickFormat.Jpeg;
                image.Quality = (uint)Math.Clamp(_options.ThumbnailQuality, 1, 100);

                cancellationToken.ThrowIfCancellationRequested();

                var thumbnailBytes = image.ToByteArray(MagickFormat.Jpeg);
                var thumbnailSizeBytes = thumbnailBytes.LongLength;

                cancellationToken.ThrowIfCancellationRequested();

                if (!_previewCacheService.EnsureThumbnailCapacity(thumbnailSizeBytes, cancellationToken))
                    throw new IOException("Insufficient free cache space.");

                var directory = Path.GetDirectoryName(fullPath)!;

                _storageGuard.ValidateStorage();

                if (Directory.Exists(_thumbnailRoot))
                    _storageGuard.ValidateDirectory(_thumbnailRoot);

                Directory.CreateDirectory(_thumbnailRoot);
                _storageGuard.ValidateDirectory(_thumbnailRoot);

                if (Directory.Exists(directory))
                    _storageGuard.ValidateDirectory(directory);

                Directory.CreateDirectory(directory);
                _storageGuard.ValidateDirectory(directory);

                var candidatePath = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");

                using (var tempStream = new FileStream(candidatePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    tempPath = candidatePath;
                    tempStream.Write(thumbnailBytes);
                }

                _storageGuard.ValidateFile(tempPath);

                cancellationToken.ThrowIfCancellationRequested();

                var currentPhoto = _repository.GetById(photo.Id);

                if (currentPhoto == null ||
                    currentPhoto.RelativePath != photo.RelativePath ||
                    currentPhoto.LastModified != photo.LastModified ||
                    currentPhoto.SizeBytes != photo.SizeBytes ||
                    currentPhoto.IndexedAt != photo.IndexedAt)
                {
                    return null;
                }

                _storageGuard.ValidateFile(tempPath);
                _storageGuard.ValidateDirectory(directory);

                if (!_previewCacheService.HasMinimumFreeSpace())
                    throw new IOException("Insufficient free cache space.");

                cancellationToken.ThrowIfCancellationRequested();

                File.Move(tempPath, fullPath, overwrite: false);

                tempPath = null;

                if (!_repository.UpdateThumbnail(photo, relativePath))
                    return null;

                _logger.LogDebug("Thumbnail generated: {PhotoId}", photo.Id);

                return fullPath;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Thumbnail generation failed: {PhotoId}", photo.Id);

                throw;
            }
            finally
            {
                if (tempPath != null)
                {
                    try
                    {
                        _storageGuard.ValidateFile(tempPath);

                        File.Delete(tempPath);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to delete temporary thumbnail: {TempPath}", tempPath);
                    }
                }
            }
        }

        private string GetThumbnailPath(PhotoEntity photo)
        {
            var version = $"{photo.LastModified.Ticks:x}-{photo.SizeBytes:x}-{_options.ThumbnailSize}-{_options.ThumbnailQuality}";

            return Path.Combine(photo.Id[..2], $"{photo.Id}-{version}.jpg");
        }

        private static bool IsValidId(string id)
        {
            return !string.IsNullOrWhiteSpace(id) && id.Length == 64 && id.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
        }
    }
}