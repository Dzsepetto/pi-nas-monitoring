using pi_admin_api.Models.Photos;

namespace pi_admin_api.Repositories.Interfaces
{
    public interface IPhotoRepository
    {
        PhotoEntity? GetById(string id);

        PhotoEntity? GetByRelativePath(string relativePath);

        List<PhotoEntity> GetPhotos(int page, int pageSize);
        PhotoFolderPageDto GetFolders(string relativePath);
        PhotoFolderPositionDto? GetFolderPosition(string relativePath, int pageSize);

        int GetCount();

        void Upsert(PhotoEntity photo);

        void UpsertMany(IEnumerable<PhotoEntity> photos);

        bool Delete(string id);

        bool UpdateThumbnail(PhotoEntity expectedPhoto, string? thumbnailPath);

        bool UpdatePreview(PhotoEntity expectedPhoto, string? previewPath, DateTime? lastAccessedAt, long? previewSizeBytes = null);
        bool UpdatePreviewLastAccessed(PhotoEntity expectedPhoto, DateTime lastAccessedAt);
        long GetPreviewCacheSize();

        int GetPreviewsWithUnknownSizeCount();

        List<PhotoEntity> GetOldestPreviews(int limit);
        List<PhotoEntity> GetThumbnailBatch(string? afterId, int batchSize);
    }
}