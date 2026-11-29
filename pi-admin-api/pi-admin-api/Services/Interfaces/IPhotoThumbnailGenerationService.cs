using pi_admin_api.Models.Photos;

namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoThumbnailGenerationService
    {
        bool Start(int? limit = null);

        bool Cancel();

        PhotoThumbnailGenerationStatus GetStatus();
    }
}
