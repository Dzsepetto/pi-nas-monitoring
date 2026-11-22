
namespace pi_admin_api.Models.Storage;

public sealed class StorageDetailDto
{
    public string Uuid { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;

    public bool IsConnected { get; set; }
    public bool IsMounted { get; set; }

    public string? Device { get; set; }
    public string? MountPoint { get; set; }
    public string PowerState { get; set; } = "unknown";

    public long? TotalBytes { get; set; }
    public long? UsedBytes { get; set; }

    public double? UsedPercent { get; set; }
    public string? UsedText { get; set; }
    public string? FreeText { get; set; }
    public string? TotalText { get; set; }

    public int? HealthPercent { get; set; }
    public int? TemperatureC { get; set; }
    public int? PowerOnHours { get; set; }

    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public string? Interface { get; set; }

    public DateTimeOffset? DiagnosticsLastUpdated { get; set; }
    public bool DiagnosticsIsFresh { get; set; }
    public string? DiagnosticsLastError { get; set; }
}
