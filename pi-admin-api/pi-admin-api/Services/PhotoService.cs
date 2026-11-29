using Microsoft.Extensions.Options;
using pi_admin_api.Models.Photos;
using pi_admin_api.Repositories.Interfaces;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoService : IPhotoService
    {
        private readonly IPhotoRepository _repository;
        private readonly string _rootPath;

        public PhotoService(IPhotoRepository repository, IOptions<PhotoOptions> options)
        {
            _repository = repository;

            _rootPath = Path.GetFullPath(options.Value.RootPath);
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

        public PhotoDto? GetPhoto(string id)
        {
            var entity = _repository.GetById(id);

            return entity == null ? null : MapToDto(entity);
        }

        public FileStream? OpenPhoto(string id)
        {
            var entity = _repository.GetById(id);

            if (entity == null)
            {
                return null;
            }

            var fullPath = GetSafePath(entity.RelativePath);

            if (fullPath == null)
            {
                return null;
            }

            try
            {
                if (!File.Exists(fullPath))
                {
                    return null;
                }

                return new FileStream(
                    fullPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    65536,
                    FileOptions.Asynchronous |
                    FileOptions.SequentialScan);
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

        private string? GetSafePath( string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            {
                return null;
            }

            var fullPath = Path.GetFullPath(Path.Combine(_rootPath, relativePath));

            var checkedRelativePath = Path.GetRelativePath(_rootPath, fullPath);

            if (Path.IsPathRooted(checkedRelativePath) || checkedRelativePath == ".." || checkedRelativePath.StartsWith(".." + Path.DirectorySeparatorChar))
            {
                return null;
            }

            try
            {
                var currentPath = _rootPath;

                if (File.GetAttributes(currentPath).HasFlag(FileAttributes.ReparsePoint))
                {
                    return null;
                }

                var segments = checkedRelativePath.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

                foreach (var segment in segments)
                {
                    currentPath = Path.Combine(currentPath, segment);

                    if (File.GetAttributes(currentPath).HasFlag(FileAttributes.ReparsePoint))
                    {
                        return null;
                    }
                }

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