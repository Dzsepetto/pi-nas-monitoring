using Microsoft.Extensions.Options;
using pi_admin_api.Models.Photos;
using pi_admin_api.Repositories.Interfaces;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoService : IPhotoService
    {
        private readonly IPhotoRepository _repository;
        private readonly IStorageGuard _storageGuard;
        private readonly INasConfigService _nasConfigService;
        private readonly string _legacyRootPath;

        public PhotoService(IPhotoRepository repository, IOptions<PhotoOptions> options, IStorageGuard storageGuard, INasConfigService nasConfigService)
        {
            _repository = repository;
            _storageGuard = storageGuard;
            _nasConfigService = nasConfigService;
            _legacyRootPath = Path.GetFullPath(options.Value.RootPath);
        }

        public PhotoPageDto GetPhotos(int page, int pageSize)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 200);

            var entities = _repository.GetPhotos(page, pageSize);

            var totalCount = _repository.GetCount();

            return new PhotoPageDto
            {
                Photos = entities.Select(MapToDto).ToList(),

                Page = page,

                PageSize = pageSize,

                TotalCount = totalCount,

                HasMore = (long)page * pageSize < totalCount
            };
        }

        public PhotoFolderPageDto GetFolders(string relativePath)
        {
            return _repository.GetFolders(relativePath);
        }
        public PhotoFolderPositionDto? GetFolderPosition(string relativePath, int pageSize)
        {
            return _repository.GetFolderPosition(relativePath, pageSize);
        }

        public PhotoDto? GetPhoto(string id)
        {
            var entity = _repository.GetById(id);

            return entity == null ? null : MapToDto(entity);
        }

        public async Task<FileStream?> OpenPhotoAsync(string id, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var entity = _repository.GetById(id);

            if (entity == null)
                return null;

            var config = _nasConfigService.GetPhotoConfig();

            if (!config.Enabled)
                return null;

            var storage = await _storageGuard.ResolvePathAsync(config.StorageUuid, config.RelativePath, cancellationToken);

            if (!storage.IsAvailable || storage.ResolvedPath == null)
                return null;

            var rootPath = Path.GetFullPath(storage.ResolvedPath);

            if (!string.Equals(rootPath, _legacyRootPath, StringComparison.Ordinal))
                return null;

            var fullPath = GetSafePath(rootPath, entity.RelativePath);

            if (fullPath == null)
                return null;

            var currentConfig = _nasConfigService.GetPhotoConfig();

            if (!currentConfig.Enabled ||
                !string.Equals(currentConfig.StorageUuid, config.StorageUuid, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(currentConfig.RelativePath, config.RelativePath, StringComparison.Ordinal))
                return null;

            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static string? GetSafePath(string rootPath, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath) ||
                Path.IsPathRooted(relativePath) ||
                relativePath.Contains('\\') ||
                relativePath.Contains(':') ||
                relativePath.Contains('\0'))
                return null;

            var segments = relativePath.Split('/');

            if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment == "." || segment == ".."))
                return null;

            try
            {
                var root = Path.GetFullPath(rootPath);
                var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
                var rootPrefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;

                if (!fullPath.StartsWith(rootPrefix, StringComparison.Ordinal))
                    return null;

                var currentPath = root;
                var rootAttributes = File.GetAttributes(currentPath);

                if ((rootAttributes & FileAttributes.ReparsePoint) != 0 || (rootAttributes & FileAttributes.Directory) == 0)
                    return null;

                foreach (var segment in segments)
                {
                    currentPath = Path.Combine(currentPath, segment);

                    var attributes = File.GetAttributes(currentPath);

                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        return null;
                }

                var fileAttributes = File.GetAttributes(fullPath);

                if ((fileAttributes & FileAttributes.Directory) != 0)
                    return null;

                return fullPath;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }


        private static PhotoDto MapToDto(PhotoEntity entity)
        {
            return new PhotoDto
            {
                Id = entity.Id,

                FileName = entity.FileName,

                RelativePath = entity.RelativePath,

                ContentType = entity.ContentType,

                SizeBytes = entity.SizeBytes,

                TakenAt = entity.TakenAt,

                ThumbnailUrl = $"/api/photos/{entity.Id}/thumbnail",

                PreviewUrl = $"/api/photos/{entity.Id}/preview",
                
                OriginalUrl = $"/api/photos/{entity.Id}/original",

                DownloadUrl = $"/api/photos/{entity.Id}/download"
            };
        }
    }
}