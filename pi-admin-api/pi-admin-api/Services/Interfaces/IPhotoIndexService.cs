using pi_admin_api.Models.Photos;

namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoIndexService
    {
        bool Start();

        bool Cancel();

        PhotoIndexStatus GetStatus();
    }
}