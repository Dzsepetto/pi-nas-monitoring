namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoPreviewService
    {
        Task<string?> GetPreviewAsync(string id, CancellationToken cancellationToken = default);
        Task<FileStream?> OpenPreviewAsync(string id, CancellationToken cancellationToken = default);
    }
}
