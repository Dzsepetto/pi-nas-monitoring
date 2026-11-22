
using pi_admin_api.Models.HDSentinel;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services;

public sealed class DiskDiagnosticsCache
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);

    private readonly IHDSentinelService _sentinelService;
    private readonly ILogger<DiskDiagnosticsCache> _logger;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly object _sync = new();

    private DiskDiagnosticsSnapshot _snapshot = new();

    public DiskDiagnosticsCache(IHDSentinelService sentinelService, ILogger<DiskDiagnosticsCache> logger)
    {
        _sentinelService = sentinelService;
        _logger = logger;
    }

    public DiskDiagnosticsSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            return new DiskDiagnosticsSnapshot
            {
                Data = _snapshot.Data,
                LastUpdated = _snapshot.LastUpdated,
                LastAttempt = _snapshot.LastAttempt,
                LastError = _snapshot.LastError
            };
        }
    }

    public async Task<DiskDiagnosticsSnapshot> RefreshIfStaleAsync(CancellationToken cancellationToken = default)
    {
        return await RefreshInternalAsync(false, cancellationToken);
    }

    public async Task<DiskDiagnosticsSnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        return await RefreshInternalAsync(true, cancellationToken);
    }

    private async Task<DiskDiagnosticsSnapshot> RefreshInternalAsync(bool force, CancellationToken cancellationToken)
    {
        var initialSnapshot = GetSnapshot();

        if (!force && IsFresh(initialSnapshot))
        {
            return initialSnapshot;
        }

        await _refreshLock.WaitAsync(cancellationToken);

        try
        {
            var currentSnapshot = GetSnapshot();

            if (!force && IsFresh(currentSnapshot))
            {
                return currentSnapshot;
            }

            // If another request completed a successful scan while this
            // request was waiting, reuse that result even for force requests.
            if (currentSnapshot.LastUpdated.HasValue &&
                (!initialSnapshot.LastUpdated.HasValue ||
                 currentSnapshot.LastUpdated > initialSnapshot.LastUpdated))
            {
                return currentSnapshot;
            }

            lock (_sync)
            {
                _snapshot.LastAttempt = DateTimeOffset.UtcNow;
                _snapshot.LastError = null;
            }

            try
            {
                _logger.LogInformation("Starting HDSentinel scan. Force={Force}", force);

                var data = await _sentinelService.GetDiskStatusAsync(cancellationToken);

                if (data is null || data.Disks is null || data.Disks.Count == 0)
                {
                    throw new InvalidOperationException("HDSentinel returned no disk data.");
                }

                lock (_sync)
                {
                    _snapshot = new DiskDiagnosticsSnapshot
                    {
                        Data = data,
                        LastUpdated = DateTimeOffset.UtcNow,
                        LastAttempt = _snapshot.LastAttempt,
                        LastError = null
                    };
                }

                _logger.LogInformation("HDSentinel scan completed successfully.");

                return GetSnapshot();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "HDSentinel scan failed.");

                lock (_sync)
                {
                    _snapshot.LastError = ex.Message;
                }

                return GetSnapshot();
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private static bool IsFresh(DiskDiagnosticsSnapshot snapshot)
    {
        return snapshot.LastUpdated.HasValue && DateTimeOffset.UtcNow - snapshot.LastUpdated.Value < CacheDuration;
    }
}
