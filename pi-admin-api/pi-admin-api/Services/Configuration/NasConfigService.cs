using System.Text.Json;
using pi_admin_api.Models.Configuration;
using pi_admin_api.Models.Storage;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class NasConfigService : INasConfigService
    {
        private readonly IPhotoLibraryIdentityService _identityService;
        private readonly string _configPath;
        private readonly ILogger<NasConfigService> _logger;
        private readonly object _lock = new();

        private NasConfig _config;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };

        public NasConfigService(IConfiguration configuration, ILogger<NasConfigService> logger, IPhotoLibraryIdentityService identityService)
        {
            _identityService = identityService;
            _logger = logger;

            var configPath = configuration["NasConfig:Path"];

            if (string.IsNullOrWhiteSpace(configPath))
                throw new InvalidOperationException("NAS configuration path is missing.");

            if (!Path.IsPathFullyQualified(configPath))
                throw new InvalidOperationException("NAS configuration path must be absolute.");

            _configPath = Path.GetFullPath(configPath);
            _config = LoadConfig();
        }

        public NasConfig GetConfig()
        {
            lock (_lock)
            {
                return Clone(_config);
            }
        }

        public StorageConfigItem? GetStorageConfig(string uuid)
        {
            lock (_lock)
            {
                if (!_config.Storages.TryGetValue(uuid, out var storage))
                    return null;

                return Clone(storage);
            }
        }

        public PhotoLibraryConfig GetPhotoConfig()
        {
            lock (_lock)
            {
                return Clone(_config.Photos);
            }
        }
        public PhotoCacheConfig GetPhotoCacheConfig()
        {
            lock (_lock)
            {
                return Clone(_config.PhotoCache);
            }
        }

        public void UpdateConfig(NasConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);

            lock (_lock)
            {
                var updatedConfig = Clone(config);

                ValidateConfig(updatedConfig);
                EnsurePhotoCacheConfigUnchanged(_config.PhotoCache, updatedConfig.PhotoCache);

                if (updatedConfig.Photos.Enabled)
                    _identityService.Validate(updatedConfig.Photos.StorageUuid, updatedConfig.Photos.RelativePath);

                SaveConfig(updatedConfig);

                _config = updatedConfig;

                _logger.LogInformation("NAS configuration updated.");
            }
        }

        public void Reload()
        {
            lock (_lock)
            {
                var updatedConfig = LoadConfig();

                EnsurePhotoCacheConfigUnchanged(_config.PhotoCache, updatedConfig.PhotoCache);

                if (updatedConfig.Photos.Enabled)
                    _identityService.Validate(updatedConfig.Photos.StorageUuid, updatedConfig.Photos.RelativePath);

                _config = updatedConfig;

                _logger.LogInformation("NAS configuration reloaded.");
            }
        }

        private NasConfig LoadConfig()
        {
            if (!File.Exists(_configPath))
                throw new FileNotFoundException("NAS configuration file not found.", _configPath);

            var json = File.ReadAllText(_configPath);
            var config = JsonSerializer.Deserialize<NasConfig>(json, JsonOptions);

            if (config == null)
                throw new InvalidOperationException("NAS configuration is empty or invalid.");

            ValidateConfig(config);

            _logger.LogInformation("NAS configuration loaded: {ConfigPath}", _configPath);

            return config;
        }

        private void SaveConfig(NasConfig config)
        {
            var directory = Path.GetDirectoryName(_configPath);

            if (string.IsNullOrWhiteSpace(directory))
                throw new InvalidOperationException("Invalid NAS configuration directory.");

            Directory.CreateDirectory(directory);

            var temporaryPath = $"{_configPath}.{Guid.NewGuid():N}.tmp";
            var json = JsonSerializer.Serialize(config, JsonOptions);

            try
            {
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (OperatingSystem.IsLinux())
                        File.SetUnixFileMode(temporaryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

                    using var writer = new StreamWriter(stream, leaveOpen: true);

                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(true);
                }

                File.Move(temporaryPath, _configPath, true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }

        private static void ValidateConfig(NasConfig config)
        {
            if (config.Version != 1)
                throw new InvalidOperationException($"Unsupported NAS configuration version: {config.Version}");

            if (config.Storages == null)
                throw new InvalidOperationException("Storage configuration is missing.");

            if (config.Photos == null)
                throw new InvalidOperationException("Photo configuration is missing.");

            ValidatePhotoCacheConfig(config.PhotoCache);

            var storages = new Dictionary<string, StorageConfigItem>(StringComparer.OrdinalIgnoreCase);

            foreach (var storage in config.Storages)
            {
                if (string.IsNullOrWhiteSpace(storage.Key))
                    throw new InvalidOperationException("Storage UUID cannot be empty.");

                if (storage.Value == null)
                    throw new InvalidOperationException($"Invalid storage configuration: {storage.Key}");

                if (!storages.TryAdd(storage.Key, storage.Value))
                    throw new InvalidOperationException($"Duplicate storage UUID: {storage.Key}");
            }

            config.Storages = storages;

            if (!config.Photos.Enabled)
                return;

            if (string.IsNullOrWhiteSpace(config.Photos.StorageUuid))
                throw new InvalidOperationException("Photo storage UUID is missing.");

            if (!config.Storages.ContainsKey(config.Photos.StorageUuid))
                throw new InvalidOperationException("Photo storage UUID is not configured.");

            if (string.IsNullOrWhiteSpace(config.Photos.RelativePath))
                throw new InvalidOperationException("Photo relative path is missing.");

            var relativePath = config.Photos.RelativePath.Replace('\\', '/');

            if (Path.IsPathRooted(relativePath) || relativePath.Contains(':') || relativePath.Contains('\0'))
                throw new InvalidOperationException("Photo path must be relative.");

            var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length == 0 || segments.Any(segment => segment == ".." || segment == "."))
                throw new InvalidOperationException("Photo relative path contains invalid segments.");

            config.Photos.RelativePath = string.Join("/", segments);
        }

        private static void EnsurePhotoCacheConfigUnchanged(PhotoCacheConfig current, PhotoCacheConfig updated)
        {
            if (!string.Equals(current.StorageUuid, updated.StorageUuid, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(current.RelativePath, updated.RelativePath, StringComparison.Ordinal) ||
                current.PreviewCacheMaxBytes != updated.PreviewCacheMaxBytes ||
                current.MinimumFreeSpaceBytes != updated.MinimumFreeSpaceBytes ||
                current.EvictionBufferBytes != updated.EvictionBufferBytes ||
                current.EvictionBatchSize != updated.EvictionBatchSize)
            {
                throw new InvalidOperationException("Photo cache configuration changes require an API restart.");
            }
        }

        private static void ValidatePhotoCacheConfig(PhotoCacheConfig config)
        {
            if (config == null)
                throw new InvalidOperationException("Photo cache configuration is missing.");

            if (string.IsNullOrWhiteSpace(config.StorageUuid))
                throw new InvalidOperationException("Photo cache storage UUID is missing.");

            config.StorageUuid = config.StorageUuid.Trim();

            if (!System.Text.RegularExpressions.Regex.IsMatch(config.StorageUuid, @"^[a-zA-Z0-9-]+$"))
                throw new InvalidOperationException("Invalid photo cache storage UUID.");

            if (string.IsNullOrWhiteSpace(config.RelativePath))
                throw new InvalidOperationException("Photo cache relative path is missing.");

            var relativePath = config.RelativePath.Replace('\\', '/');

            if (Path.IsPathRooted(relativePath) || relativePath.Contains(':') || relativePath.Contains('\0'))
                throw new InvalidOperationException("Photo cache path must be relative.");

            var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length == 0 || segments.Any(segment => segment == ".." || segment == "." || string.IsNullOrWhiteSpace(segment)))
                throw new InvalidOperationException("Photo cache relative path contains invalid segments.");

            config.RelativePath = string.Join("/", segments);

            if (config.PreviewCacheMaxBytes <= 0)
                throw new InvalidOperationException("Preview cache maximum size must be positive.");

            if (config.MinimumFreeSpaceBytes <= 0)
                throw new InvalidOperationException("Minimum free cache space must be positive.");

            if (config.EvictionBufferBytes < 0 || config.EvictionBufferBytes >= config.PreviewCacheMaxBytes)
                throw new InvalidOperationException("Invalid preview cache eviction buffer.");

            if (config.MinimumFreeSpaceBytes > long.MaxValue - config.EvictionBufferBytes)
                throw new InvalidOperationException("Cache free space target is too large.");

            if (config.EvictionBatchSize <= 0 || config.EvictionBatchSize > 1000)
                throw new InvalidOperationException("Preview cache eviction batch size must be between 1 and 1000.");
        }

        private static T Clone<T>(T value)
        {
            var json = JsonSerializer.Serialize(value, JsonOptions);
            var result = JsonSerializer.Deserialize<T>(json, JsonOptions);

            if (result == null)
                throw new InvalidOperationException("Failed to clone NAS configuration.");

            if (result is NasConfig config)
                config.Storages = new Dictionary<string, StorageConfigItem>(config.Storages, StringComparer.OrdinalIgnoreCase);

            return result;
        }
    }
}