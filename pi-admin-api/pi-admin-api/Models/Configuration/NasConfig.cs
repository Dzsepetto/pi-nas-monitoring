using pi_admin_api.Models.Storage;

namespace pi_admin_api.Models.Configuration
{
    public class NasConfig
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, StorageConfigItem> Storages { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public PhotoLibraryConfig Photos { get; set; } = new();
        public PhotoCacheConfig PhotoCache { get; set; } = new();
    }
}