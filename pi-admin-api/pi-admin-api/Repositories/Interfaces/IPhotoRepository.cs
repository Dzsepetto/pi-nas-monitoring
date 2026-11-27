using pi_admin_api.Models.Photos;

namespace pi_admin_api.Repositories.Interfaces
{
    public interface IPhotoRepository
    {
        PhotoEntity? GetById(string id);

        PhotoEntity? GetByRelativePath(string relativePath);

        List<PhotoEntity> GetPhotos(int page, int pageSize);

        int GetCount();

        void Upsert(PhotoEntity photo);

        void UpsertMany(IEnumerable<PhotoEntity> photos);

        bool Delete(string id);

        void UpdateThumbnail(
            string id,
            string? thumbnailPath);

        void UpdatePreview(
            string id,
            string? previewPath,
            DateTime? lastAccessedAt);

        void UpdatePreviewLastAccessed(
            string id,
            DateTime lastAccessedAt);

        List<PhotoEntity> GetOldestPreviews(int limit);
    }
}