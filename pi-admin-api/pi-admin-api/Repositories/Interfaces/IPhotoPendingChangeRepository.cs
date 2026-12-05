using pi_admin_api.Models.Photos;

namespace pi_admin_api.Repositories.Interfaces
{
    public interface IPhotoPendingChangeRepository
    {
        void Upsert(string relativePath, PhotoChangeType changeType);
        List<PhotoPendingChange> GetPendingChanges(int limit = 1000);
        int GetCount();
        bool Delete(string relativePath, string version);

        PhotoSyncState GetSyncState();
        void RequireFullScan(string reason);

        bool CompleteQuickSync(long expectedVersion);
        bool CompleteFullScan(long expectedVersion);
    }
}