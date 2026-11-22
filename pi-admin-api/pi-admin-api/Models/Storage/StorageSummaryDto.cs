namespace pi_admin_api.Models.Storage;

public sealed class StorageSummaryDto
{
    public string Uuid { get; set; } = "";
    public string DisplayName { get; set; } = "";

    public bool IsConnected { get; set; }
    public bool IsMounted { get; set; }

    public string? Device { get; set; }
    public string? MountPoint { get; set; }

    public string PowerState { get; set; } = "unknown";

    public long? TotalBytes { get; set; }
    public long? UsedBytes { get; set; }

    public DateTimeOffset LastUpdated { get; set; }
}
