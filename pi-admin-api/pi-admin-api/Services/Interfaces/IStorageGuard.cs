using pi_admin_api.Models.Storage;

namespace pi_admin_api.Services.Interfaces
{
    public interface IStorageGuard
    {
        Task<StorageGuardResult> CheckStorageAsync(string uuid, CancellationToken cancellationToken = default);
        Task<StorageGuardResult> ResolvePathAsync(string uuid, string relativePath, CancellationToken cancellationToken = default);
        Task<StorageGuardResult> CheckPhotoStorageAsync(CancellationToken cancellationToken = default);
    }
}