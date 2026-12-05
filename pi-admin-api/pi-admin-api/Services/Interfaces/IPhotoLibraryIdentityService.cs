namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoLibraryIdentityService
    {
        void Validate(string storageUuid, string relativePath);
    }
}