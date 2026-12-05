using pi_admin_api.Models.Photos;

namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoCacheCleanupService
    {
        Task<PhotoCacheCleanupResult> ScanAsync(CancellationToken cancellationToken = default);
        Task<PhotoCacheCleanupResult> CleanupAsync(CancellationToken cancellationToken = default);
        Task<PhotoCacheCleanupResult> ScanDuringSyncAsync(CancellationToken cancellationToken = default);
    }
}