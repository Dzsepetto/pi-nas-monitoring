using pi_admin_api.Models.Photos;

namespace pi_admin_api.Services.Interfaces;

public interface IPhotoService
{
    PhotoPageDto GetPhotos(int page, int pageSize);
    PhotoFolderPageDto GetFolders(string relativePath);
    PhotoFolderPositionDto? GetFolderPosition(string relativePath, int pageSize);

    PhotoDto? GetPhoto(string id);

    Task<FileStream?> OpenPhotoAsync(string id, CancellationToken cancellationToken = default);
}