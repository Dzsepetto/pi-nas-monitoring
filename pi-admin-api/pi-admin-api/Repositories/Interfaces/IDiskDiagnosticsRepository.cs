using pi_admin_api.Models.HDSentinel;

namespace pi_admin_api.Repositories.Interfaces
{
    public interface IDiskDiagnosticsRepository
    {
        void Save(HdSentinelStatusResponse data, DateTimeOffset scannedAt, DateTimeOffset startedAt);

        DiskDiagnosticsSnapshot GetLatest();
    }
}