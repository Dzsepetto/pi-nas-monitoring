using pi_admin_api.Models.Photos;

namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoSyncService
    {
        bool Start(PhotoSyncMode mode);
        bool Cancel();
        PhotoSyncStatus GetStatus();
    }
}