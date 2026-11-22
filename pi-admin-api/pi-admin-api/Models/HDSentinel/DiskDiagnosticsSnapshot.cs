namespace pi_admin_api.Models.HDSentinel;

public sealed class DiskDiagnosticsSnapshot
{
    public HdSentinelStatusResponse? Data { get; set; }

    public DateTimeOffset? LastUpdated { get; set; }

    public DateTimeOffset? LastAttempt { get; set; }

    public string? LastError { get; set; }

    public bool HasData => Data is not null;

    public bool IsFresh => LastUpdated.HasValue && DateTimeOffset.UtcNow - LastUpdated.Value < TimeSpan.FromMinutes(5);
}
