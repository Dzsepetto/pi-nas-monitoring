namespace pi_admin_api.Models.Storage;

public sealed class StoragePowerSettingsDto
{
    public string Uuid { get; set; } = string.Empty;

    public string PowerState { get; set; } = "unknown";

    public bool IsSupported { get; set; }

    public int? IdleTimeoutSeconds { get; set; }

    public bool? AutomaticStandbyEnabled =>
        IdleTimeoutSeconds.HasValue
            ? IdleTimeoutSeconds.Value > 0
            : null;

    public DateTimeOffset? PowerStateCheckedAt { get; set; }

    public bool ServiceRunning { get; set; }

    public string? PowerStateError { get; set; }
}