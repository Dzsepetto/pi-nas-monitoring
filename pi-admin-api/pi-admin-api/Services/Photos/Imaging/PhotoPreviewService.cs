using ImageMagick;
using Microsoft.Extensions.Options;
using pi_admin_api.Models.Photos;
using pi_admin_api.Repositories.Interfaces;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoPreviewService : IPhotoPreviewService
    {
        private readonly IPhotoRepository _repository;
        private readonly IPhotoService _photoService;
        private readonly IPhotoCacheGuard _cacheGuard;
        private readonly PhotoOptions _options;
        private readonly ILogger<PhotoPreviewService> _logger;
        private readonly IPhotoPreviewCacheService _previewCacheService;
        private readonly IPhotoCacheStorageGuard _storageGuard;

        private readonly string _previewRoot;
        private readonly SemaphoreSlim _processingSemaphore;

        private readonly SemaphoreSlim[] _photoLocks =
            Enumerable.Range(0, 256)
                .Select(_ => new SemaphoreSlim(1, 1))
                .ToArray();

        public PhotoPreviewService(IPhotoRepository repository, IPhotoService photoService, IOptions<PhotoOptions> options, ILogger<PhotoPreviewService> logger, IPhotoCacheGuard cacheGuard, IPhotoPreviewCacheService previewCacheService, IPhotoCacheStorageGuard storageGuard)
        {
            _repository = repository;
            _photoService = photoService;
            _cacheGuard = cacheGuard;
            _options = options.Value;
            _logger = logger;
            _previewCacheService = previewCacheService;
            _storageGuard = storageGuard;

            _previewRoot = Path.Combine(_storageGuard.CacheRoot, "previews");
            _processingSemaphore = new SemaphoreSlim(1, 1);
        }


        public async Task<string?> GetPreviewAsync(string id, CancellationToken cancellationToken = default)
        {
            using var cacheLease = await _cacheGuard.AcquireAsync(cancellationToken);

            return await GetPreviewCoreAsync(id, cancellationToken);
        }

        private async Task<string?> GetPreviewCoreAsync(string id, CancellationToken cancellationToken)
        {
            if (!IsValidId(id))
            {
                return null;
            }

            _storageGuard.ValidateStorage();

            var lockIndex = Convert.ToInt32(id[..2], 16);
            var photoLock = _photoLocks[lockIndex];

            await photoLock.WaitAsync(cancellationToken);

            try
            {
                var photo = _repository.GetById(id);

                if (photo == null)
                {
                    return null;
                }

                var relativePath = GetPreviewPath(photo);
                var fullPath = Path.Combine(_previewRoot, relativePath);

                if (File.Exists(fullPath))
                {
                    _storageGuard.ValidateFile(fullPath);

                    var previewSizeBytes = new FileInfo(fullPath).Length;

                    if (photo.PreviewPath != relativePath || photo.PreviewSizeBytes != previewSizeBytes)
                    {
                        if (!_repository.UpdatePreview(photo, relativePath, DateTime.UtcNow, previewSizeBytes))
                            return null;
                    }
                    else
                    {
                        if (!_repository.UpdatePreviewLastAccessed(photo, DateTime.UtcNow))
                            return null;
                    }

                    return fullPath;
                }

                await _processingSemaphore.WaitAsync(cancellationToken);

                try
                {
                    return await Task.Run(() => GeneratePreviewAsync(photo, relativePath, fullPath, cancellationToken), cancellationToken);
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
        public async Task<FileStream?> OpenPreviewAsync(string id, CancellationToken cancellationToken = default)
        {
            using var cacheLease = await _cacheGuard.AcquireAsync(cancellationToken);

            var path = await GetPreviewCoreAsync(id, cancellationToken);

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

        private async Task<string?> GeneratePreviewAsync(PhotoEntity photo, string relativePath, string fullPath, CancellationToken cancellationToken)
        {
            string? tempPath = null;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                _storageGuard.ValidateStorage();

                if (!_previewCacheService.EnsureCapacity(0, photo.Id, cancellationToken))
                    return null;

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

                var size = (uint)Math.Clamp(_options.PreviewMaxSize, 256, 4096);

                image.ColorSpace = ColorSpace.sRGB;
                image.BackgroundColor = MagickColors.White;
                image.Alpha(AlphaAction.Remove);

                if (image.Width > size || image.Height > size)
                {
                    image.Resize(new MagickGeometry(size, size) { IgnoreAspectRatio = false });
                }

                image.ResetPage();
                image.Strip();

                image.Format = MagickFormat.Jpeg;
                image.Quality = (uint)Math.Clamp(_options.PreviewQuality, 1, 100);

                cancellationToken.ThrowIfCancellationRequested();

                var previewBytes = image.ToByteArray(MagickFormat.Jpeg);
                var previewSizeBytes = previewBytes.LongLength;

                cancellationToken.ThrowIfCancellationRequested();

                if (!_previewCacheService.EnsureCapacity(previewSizeBytes, photo.Id, cancellationToken))
                    return null;

                var directory = Path.GetDirectoryName(fullPath)!;

                _storageGuard.ValidateStorage();

                if (Directory.Exists(_previewRoot))
                    _storageGuard.ValidateDirectory(_previewRoot);

                Directory.CreateDirectory(_previewRoot);
                _storageGuard.ValidateDirectory(_previewRoot);

                if (Directory.Exists(directory))
                    _storageGuard.ValidateDirectory(directory);

                Directory.CreateDirectory(directory);
                _storageGuard.ValidateDirectory(directory);

                var candidatePath = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");

                using (var tempStream = new FileStream(candidatePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    tempPath = candidatePath;
                    tempStream.Write(previewBytes);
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
                    return null;

                cancellationToken.ThrowIfCancellationRequested();

                File.Move(tempPath, fullPath, overwrite: false);

                tempPath = null;

                _previewCacheService.RegisterCreatedFile(previewSizeBytes);

                if (!_repository.UpdatePreview(photo, relativePath, DateTime.UtcNow, previewSizeBytes))
                    return null;

                _logger.LogDebug("Preview generated: {PhotoId}", photo.Id);

                return fullPath;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _previewCacheService.InvalidateCacheSize();

                _logger.LogWarning(ex, "Preview generation failed: {PhotoId}", photo.Id);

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
                        _previewCacheService.InvalidateCacheSize();

                        _logger.LogWarning(ex, "Failed to delete temporary preview: {TempPath}", tempPath);
                    }
                }
            }
        }
        private string GetPreviewPath(PhotoEntity photo)
        {
            var version = $"{photo.LastModified.Ticks:x}-{photo.SizeBytes:x}-{_options.PreviewMaxSize}-{_options.PreviewQuality}";

            return Path.Combine(photo.Id[..2], $"{photo.Id}-{version}.jpg");
        }

        private static bool IsValidId(string id)
        {
            return !string.IsNullOrWhiteSpace(id) &&
                   id.Length == 64 &&
                   id.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
        }
    }
}