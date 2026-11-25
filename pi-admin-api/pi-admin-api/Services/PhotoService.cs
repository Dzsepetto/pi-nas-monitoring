using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using pi_admin_api.Services.Interfaces;
using pi_admin_api.Models.Photos;

namespace pi_admin_api.Services;

public class PhotoService : IPhotoService
{
    private readonly string _rootPath;
    private readonly object _cacheLock = new();

    private List<PhotoDto> _photos = new();
    private Dictionary<string, PhotoDto> _photoIndex = new();

    private DateTime _lastScan = DateTime.MinValue;

    private readonly TimeSpan _cacheDuration =
        TimeSpan.FromMinutes(5);

    private static readonly Dictionary<string, string> ContentTypes =
        new(StringComparer.OrdinalIgnoreCase)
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

    public PhotoService(IOptions<PhotoOptions> options)
    {
        _rootPath = Path.GetFullPath(options.Value.RootPath);
    }

    public PhotoPageDto GetPhotos(int page, int pageSize)
    {
        EnsureCache();

        lock (_cacheLock)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 200);

            long skip = (long)(page - 1) * pageSize;

            var photos = skip >= _photos.Count
                ? new List<PhotoDto>()
                : _photos
                    .Skip((int)skip)
                    .Take(pageSize)
                    .ToList();

            return new PhotoPageDto
            {
                Photos = photos,
                Page = page,
                PageSize = pageSize,
                TotalCount = _photos.Count,
                HasMore = (long)page * pageSize < _photos.Count
            };
        }
    }

    public PhotoDto? GetPhoto(string id)
    {
        EnsureCache();

        lock (_cacheLock)
        {
            return _photoIndex.TryGetValue(id, out var photo)
                ? photo
                : null;
        }
    }

    public FileStream? OpenPhoto(string id)
    {
        var photo = GetPhoto(id);

        if (photo is null)
            return null;

        var fullPath = Path.GetFullPath(
            Path.Combine(_rootPath, photo.RelativePath)
        );

        var relativePath = Path.GetRelativePath(
            _rootPath,
            fullPath
        );

        if (Path.IsPathRooted(relativePath) ||
            relativePath == ".." ||
            relativePath.StartsWith(
                ".." + Path.DirectorySeparatorChar))
        {
            return null;
        }

        if (!File.Exists(fullPath))
            return null;

        // Do not follow symbolic links.
        var currentPath = _rootPath;

        foreach (var segment in relativePath.Split(
            Path.DirectorySeparatorChar,
            StringSplitOptions.RemoveEmptyEntries))
        {
            currentPath = Path.Combine(currentPath, segment);

            if (File.GetAttributes(currentPath)
                .HasFlag(FileAttributes.ReparsePoint))
            {
                return null;
            }
        }

        try
        {
            return new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 65536,
                options: FileOptions.Asynchronous |
                         FileOptions.SequentialScan
            );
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

    private void EnsureCache()
    {
        lock (_cacheLock)
        {
            if (DateTime.UtcNow - _lastScan < _cacheDuration)
                return;

            ScanPhotos();

            _lastScan = DateTime.UtcNow;
        }
    }

    private void ScanPhotos()
    {
        if (!Directory.Exists(_rootPath))
        {
            throw new DirectoryNotFoundException(
                "The configured photo library is unavailable."
            );
        }

        var enumerationOptions = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        var photos = new List<PhotoDto>();

        foreach (var filePath in Directory.EnumerateFiles(
            _rootPath,
            "*",
            enumerationOptions))
        {
            var extension = Path.GetExtension(filePath);

            if (!ContentTypes.TryGetValue(
                extension,
                out var contentType))
            {
                continue;
            }

            var fileInfo = new FileInfo(filePath);

            var relativePath = Path.GetRelativePath(
                _rootPath,
                filePath
            );

            var id = GenerateId(relativePath);

            photos.Add(new PhotoDto
            {
                Id = id,
                FileName = fileInfo.Name,
                RelativePath = relativePath,
                ContentType = contentType,
                SizeBytes = fileInfo.Length,
                TakenAt = fileInfo.LastWriteTimeUtc,
                OriginalUrl = $"/api/photos/{id}/original",
                DownloadUrl = $"/api/photos/{id}/download"
            });
        }

        _photos = photos
            .OrderByDescending(photo => photo.TakenAt)
            .ThenBy(photo => photo.Id)
            .ToList();

        _photoIndex = _photos.ToDictionary(
            photo => photo.Id
        );
    }

    private static string GenerateId(string relativePath)
    {
        var normalizedPath = relativePath.Replace('\\', '/');

        var bytes = Encoding.UTF8.GetBytes(normalizedPath);

        var hash = SHA256.HashData(bytes);

        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}