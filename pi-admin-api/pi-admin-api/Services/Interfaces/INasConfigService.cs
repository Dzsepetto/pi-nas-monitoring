using pi_admin_api.Models.Configuration;
using pi_admin_api.Models.Storage;

namespace pi_admin_api.Services.Interfaces
{
    public interface INasConfigService
    {
        NasConfig GetConfig();
        StorageConfigItem? GetStorageConfig(string uuid);
        PhotoLibraryConfig GetPhotoConfig();
        PhotoCacheConfig GetPhotoCacheConfig();
        void UpdateConfig(NasConfig config);
        void Reload();
    }
}