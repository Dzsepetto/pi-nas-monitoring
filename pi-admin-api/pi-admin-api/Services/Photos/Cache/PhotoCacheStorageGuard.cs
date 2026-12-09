using Microsoft.Extensions.Options;
using pi_admin_api.Models.Photos;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoCacheStorageGuard : IPhotoCacheStorageGuard
    {
        private readonly string _storageUuid;
        private readonly string _mountPath;
        private readonly string _mountId;

        public string CacheRoot { get; }

        public PhotoCacheStorageGuard(INasConfigService nasConfigService, IOptions<PhotoOptions> options)
        {
            var config = nasConfigService.GetPhotoCacheConfig();

            _storageUuid = config.StorageUuid;

            var mount = GetStorageMount();

            _mountPath = mount.MountPath;
            _mountId = mount.Id;

            CacheRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(_mountPath, config.RelativePath)));

            if (!IsInsidePath(CacheRoot, _mountPath) || CacheRoot == _mountPath)
                throw new InvalidOperationException("Invalid cache root path.");

            var photoRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Value.RootPath));

            if (IsInsidePath(CacheRoot, photoRoot) || IsInsidePath(photoRoot, CacheRoot))
                throw new InvalidOperationException("Cache and original photo paths must not overlap.");

            ValidateStorage();
        }

        public void ValidateStorage()
        {
            var mount = GetStorageMount();

            if (mount.MountPath != _mountPath || mount.Id != _mountId)
                throw new IOException("Cache storage mount has changed.");

            foreach (var entry in ReadMounts())
            {
                if (entry.Id == _mountId)
                    continue;

                if (IsInsidePath(entry.MountPath, CacheRoot) || (IsInsidePath(CacheRoot, entry.MountPath) && IsInsidePath(entry.MountPath, _mountPath)))
                    throw new IOException($"Unexpected cache mount: {entry.MountPath}");
            }

            ValidateDirectoryPath(CacheRoot);
        }

        public void ValidateDirectory(string path)
        {
            var fullPath = Path.GetFullPath(path);

            if (!IsInsidePath(fullPath, CacheRoot))
                throw new IOException($"Directory is outside the cache: {fullPath}");

            ValidateStorage();
            ValidateDirectoryPath(fullPath);
        }

        public void ValidateFile(string path)
        {
            var fullPath = Path.GetFullPath(path);

            if (!IsInsidePath(fullPath, CacheRoot) || fullPath == CacheRoot)
                throw new IOException($"File is outside the cache: {fullPath}");

            ValidateDirectory(Path.GetDirectoryName(fullPath)!);

            var attributes = File.GetAttributes(fullPath);

            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException($"Invalid cache file: {fullPath}");
        }

        public long GetAvailableFreeSpace()
        {
            ValidateStorage();

            var drive = new DriveInfo(_mountPath);

            if (!drive.IsReady)
                throw new IOException("Cache storage is unavailable.");

            return drive.AvailableFreeSpace;
        }

        private MountEntry GetStorageMount()
        {
            if (!OperatingSystem.IsLinux())
                throw new PlatformNotSupportedException("Cache storage validation requires Linux.");

            var uuidPath = Path.Combine("/dev/disk/by-uuid", _storageUuid);
            var device = new FileInfo(uuidPath).ResolveLinkTarget(true);

            if (device == null || !device.Exists)
                throw new IOException("Configured cache storage is unavailable.");

            var matches = new List<MountEntry>();

            foreach (var entry in ReadMounts())
            {
                if (entry.Root != "/" || !entry.Source.StartsWith("/dev/", StringComparison.Ordinal))
                    continue;

                var source = new FileInfo(entry.Source);
                var sourceDevice = source.ResolveLinkTarget(true)?.FullName ?? source.FullName;

                if (string.Equals(sourceDevice, device.FullName, StringComparison.Ordinal))
                    matches.Add(entry);
            }

            if (matches.Count != 1)
                throw new IOException("Cache storage must have exactly one filesystem root mount.");

            return matches[0];
        }

        private static List<MountEntry> ReadMounts()
        {
            var mounts = new List<MountEntry>();

            foreach (var line in File.ReadLines("/proc/self/mountinfo"))
            {
                var sections = line.Split(" - ", 2, StringSplitOptions.None);

                if (sections.Length != 2)
                    throw new IOException("Invalid mount information.");

                var mountFields = sections[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var sourceFields = sections[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);

                if (mountFields.Length < 6 || sourceFields.Length < 3)
                    throw new IOException("Invalid mount information.");

                mounts.Add(new MountEntry(mountFields[0], Path.GetFullPath(DecodeMountPath(mountFields[4])), DecodeMountPath(mountFields[3]), DecodeMountPath(sourceFields[1])));
            }

            return mounts;
        }

        private static bool IsInsidePath(string path, string root)
        {
            var relativePath = Path.GetRelativePath(root, path);

            return !Path.IsPathRooted(relativePath) && relativePath != ".." && !relativePath.StartsWith("../", StringComparison.Ordinal);
        }

        private static void ValidateDirectoryPath(string path)
        {
            DirectoryInfo? directory = new DirectoryInfo(path);

            while (directory != null)
            {
                var attributes = File.GetAttributes(directory.FullName);

                if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"Invalid cache directory: {directory.FullName}");

                directory = directory.Parent;
            }
        }

        private static string DecodeMountPath(string path)
        {
            return path.Replace("\\040", " ").Replace("\\011", "\t").Replace("\\012", "\n").Replace("\\134", "\\");
        }

        private sealed record MountEntry(string Id, string MountPath, string Root, string Source);
    }
}