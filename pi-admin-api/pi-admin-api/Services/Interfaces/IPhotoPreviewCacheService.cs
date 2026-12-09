namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoPreviewCacheService
    {
        long GetActualCacheSize(CancellationToken cancellationToken = default);
        long GetAvailableFreeSpace();
        long GetRequiredFreeBytes(long cacheSizeBytes, long incomingBytes, bool incomingAlreadyOnDisk = false);
        long GetTrackedCacheSize(CancellationToken cancellationToken = default);
        void RegisterCreatedFile(long sizeBytes);
        void RegisterDeletedFile(long sizeBytes);
        void InvalidateCacheSize();
        long EvictPreviews(long requiredBytes, string? protectedPhotoId = null, CancellationToken cancellationToken = default);
        bool EnsureCapacity(long incomingBytes, string? protectedPhotoId = null, CancellationToken cancellationToken = default);
        bool EnsureThumbnailCapacity(long incomingBytes, CancellationToken cancellationToken = default);
        bool HasMinimumFreeSpace();

    }
}