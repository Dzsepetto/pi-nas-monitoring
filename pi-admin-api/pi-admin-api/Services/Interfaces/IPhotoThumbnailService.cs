namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoThumbnailService
    {
        Task<string?> GetThumbnailAsync(string id, CancellationToken cancellationToken = default);
    }
}