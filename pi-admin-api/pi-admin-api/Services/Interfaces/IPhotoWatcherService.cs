namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoWatcherService
    {
        Task FlushPendingChangesAsync(CancellationToken cancellationToken = default);
    }
}