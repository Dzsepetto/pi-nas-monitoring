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

        private readonly string _previewRoot;
        private readonly SemaphoreSlim _processingSemaphore;

        private readonly SemaphoreSlim[] _photoLocks =
            Enumerable.Range(0, 256)
                .Select(_ => new SemaphoreSlim(1, 1))
                .ToArray();

        public PhotoPreviewService(IPhotoRepository repository, IPhotoService photoService, IOptions<PhotoOptions> options, ILogger<PhotoPreviewService> logger, IPhotoCacheGuard cacheGuard)
        {
            _repository = repository;
            _photoService = photoService;
            _cacheGuard = cacheGuard;
            _options = options.Value;
            _logger = logger;

            _previewRoot = Path.GetFullPath(Path.Combine(_options.CachePath, "previews"));

            _processingSemaphore = new SemaphoreSlim(1, 1);
        }

        public async Task<string?> GetPreviewAsync(string id, CancellationToken cancellationToken = default)
        {
            if (!IsValidId(id))
            {
                return null;
            }

            var lockIndex = Convert.ToInt32(id[..2], 16);
            var photoLock = _photoLocks[lockIndex];

            await photoLock.WaitAsync(cancellationToken);

            try
            {
                using var cacheLease = await _cacheGuard.AcquireAsync(cancellationToken);

                var photo = _repository.GetById(id);

                if (photo == null)
                {
                    return null;
                }

                var relativePath = GetPreviewPath(photo);
                var fullPath = Path.Combine(_previewRoot, relativePath);

                if (File.Exists(fullPath))
                {
                    if (photo.PreviewPath != relativePath)
                    {
                        if (!_repository.UpdatePreview(photo, relativePath, DateTime.UtcNow))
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

        private async Task<string?> GeneratePreviewAsync(PhotoEntity photo, string relativePath, string fullPath, CancellationToken cancellationToken)
        {
            string? tempPath = null;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var drive = new DriveInfo(GetCacheMountPath());

                if (drive.AvailableFreeSpace < _options.MinimumFreeSpaceBytes)
                {
                    throw new IOException("Insufficient free cache space.");
                }

                using var source = await _photoService.OpenPhotoAsync(photo.Id, cancellationToken);

                if (source == null)
                {
                    return null;
                }

                var directory = Path.GetDirectoryName(fullPath)!;

                Directory.CreateDirectory(directory);

                tempPath = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");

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
                    image.Resize(new MagickGeometry(size, size)
                    {
                        IgnoreAspectRatio = false
                    });
                }

                image.ResetPage();
                image.Strip();

                image.Format = MagickFormat.Jpeg;
                image.Quality = (uint)Math.Clamp(_options.PreviewQuality, 1, 100);

                cancellationToken.ThrowIfCancellationRequested();

                image.Write(tempPath, MagickFormat.Jpeg);

                cancellationToken.ThrowIfCancellationRequested();

                var currentPhoto = _repository.GetById(photo.Id);

                if (currentPhoto == null ||
                    currentPhoto.LastModified != photo.LastModified ||
                    currentPhoto.SizeBytes != photo.SizeBytes)
                {
                    return null;
                }

                File.Move(tempPath, fullPath, overwrite: true);

                if (!_repository.UpdatePreview(photo, relativePath, DateTime.UtcNow))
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
                _logger.LogWarning(ex, "Preview generation failed: {PhotoId}", photo.Id);

                throw;
            }
            finally
            {
                if (tempPath != null && File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        private string GetPreviewPath(PhotoEntity photo)
        {
            var version = $"{photo.LastModified.Ticks:x}-{photo.SizeBytes:x}-{_options.PreviewMaxSize}-{_options.PreviewQuality}";

            return Path.Combine(photo.Id[..2], $"{photo.Id}-{version}.jpg");
        }

        private string GetCacheMountPath()
        {
            var cachePath = Path.GetFullPath(_options.CachePath);

            return DriveInfo.GetDrives()
                .Where(drive =>
                {
                    var relative = Path.GetRelativePath(drive.Name, cachePath);

                    return !Path.IsPathRooted(relative) &&
                           relative != ".." &&
                           !relative.StartsWith(".." + Path.DirectorySeparatorChar);
                })
                .OrderByDescending(drive => drive.Name.Length)
                .First()
                .Name;
        }

        private static bool IsValidId(string id)
        {
            return !string.IsNullOrWhiteSpace(id) &&
                   id.Length == 64 &&
                   id.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
        }
    }
}