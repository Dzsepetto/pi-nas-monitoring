using pi_admin_api.Models.HDSentinel;
using pi_admin_api.Services.Interfaces;
using pi_admin_api.Repositories.Interfaces;

namespace pi_admin_api.Services;

public sealed class DiskDiagnosticsCache
{
    private static readonly TimeSpan CacheDuration =
        TimeSpan.FromMinutes(5);

    private readonly IHDSentinelService _sentinelService;
    private readonly IDiskDiagnosticsRepository _repository;
    private readonly ILogger<DiskDiagnosticsCache> _logger;

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly object _sync = new();

    private DiskDiagnosticsSnapshot _snapshot;

    public DiskDiagnosticsCache(
        IHDSentinelService sentinelService,
        IDiskDiagnosticsRepository repository,
        ILogger<DiskDiagnosticsCache> logger)
    {
        _sentinelService = sentinelService;
        _repository = repository;
        _logger = logger;

        _snapshot = _repository.GetLatest();

        _logger.LogInformation(
            "Diagnostics cache initialized. Last successful scan: {LastUpdated}",
            _snapshot.LastUpdated);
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

    public Task<DiskDiagnosticsSnapshot> RefreshIfStaleAsync(
        CancellationToken cancellationToken = default)
    {
        return RefreshInternalAsync(false, cancellationToken);
    }

    public Task<DiskDiagnosticsSnapshot> RefreshAsync(
        CancellationToken cancellationToken = default)
    {
        return RefreshInternalAsync(true, cancellationToken);
    }

    private async Task<DiskDiagnosticsSnapshot> RefreshInternalAsync(
        bool force,
        CancellationToken cancellationToken)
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

            // Reuse a successful scan completed by another request.
            if (currentSnapshot.LastUpdated.HasValue &&
                (!initialSnapshot.LastUpdated.HasValue ||
                 currentSnapshot.LastUpdated > initialSnapshot.LastUpdated))
            {
                return currentSnapshot;
            }

            var startedAt = DateTimeOffset.UtcNow;

            lock (_sync)
            {
                _snapshot.LastAttempt = startedAt;
                _snapshot.LastError = null;
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                _logger.LogInformation(
                    "Starting HDSentinel scan. Force={Force}",
                    force);

                var data = await _sentinelService
                    .GetDiskStatusAsync(cancellationToken);

                if (data is null ||
                    data.Disks is null ||
                    data.Disks.Count == 0)
                {
                    throw new InvalidOperationException(
                        "HDSentinel returned no disk data.");
                }

                var scannedAt = DateTimeOffset.UtcNow;

                cancellationToken.ThrowIfCancellationRequested();

                // Persist the successful scan before updating the cache.
                _repository.Save(data, scannedAt, startedAt);

                lock (_sync)
                {
                    _snapshot = new DiskDiagnosticsSnapshot
                    {
                        Data = data,
                        LastUpdated = scannedAt,
                        LastAttempt = startedAt,
                        LastError = null
                    };
                }

                _logger.LogInformation(
                    "HDSentinel scan completed and saved. Disks={DiskCount}, ScannedAt={ScannedAt}",
                    data.Disks.Count,
                    scannedAt);

                return GetSnapshot();
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "HDSentinel diagnostics refresh failed. Previous snapshot retained.");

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
        return snapshot.LastUpdated.HasValue &&
               DateTimeOffset.UtcNow - snapshot.LastUpdated.Value
               < CacheDuration;
    }
}