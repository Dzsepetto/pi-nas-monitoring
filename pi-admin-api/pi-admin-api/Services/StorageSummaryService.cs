
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using pi_admin_api.Models.Storage;

namespace pi_admin_api.Services;

public sealed class StorageSummaryService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly ILogger<StorageSummaryService> _logger;

    private List<StorageSummaryDto>? _cached;
    private DateTimeOffset _expiresAt;

    public StorageSummaryService(ILogger<StorageSummaryService> logger)
    {
        _logger = logger;
    }

    public async Task<List<StorageSummaryDto>> GetSummaryAsync(CancellationToken cancellationToken)
    {
        if (_cached is not null && DateTimeOffset.UtcNow < _expiresAt)
            return _cached;

        await _refreshLock.WaitAsync(cancellationToken);

        try
        {
            if (_cached is not null && DateTimeOffset.UtcNow < _expiresAt)
                return _cached;

            try
            {
                var fresh = await CollectAsync(cancellationToken);
                _cached = fresh;
                _expiresAt = DateTimeOffset.UtcNow.Add(CacheDuration);

                return fresh;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Failed to refresh storage summary");

                if (_cached is not null)
                {
                    _expiresAt = DateTimeOffset.UtcNow.AddSeconds(5);
                    return _cached;
                }

                throw;
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<List<StorageSummaryDto>> CollectAsync(CancellationToken ct)
    {
        var configPath = Path.Combine(AppContext.BaseDirectory, "Data", "storageConfig.json");

        if (!File.Exists(configPath))
            throw new FileNotFoundException("Storage configuration missing", configPath);

        var configJson = await File.ReadAllTextAsync(configPath, ct);
        var config = JsonSerializer.Deserialize<Dictionary<string, StorageConfigItem>>(configJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new Dictionary<string, StorageConfigItem>();

        var startInfo = new ProcessStartInfo("lsblk")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in new[] { "-b", "-J", "-o", "UUID,SIZE,TYPE,MOUNTPOINT,PATH,PKNAME" })
            startInfo.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = startInfo };

        process.Start();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);

            await process.WaitForExitAsync(timeout.Token);

            var output = await stdoutTask;
            var error = await stderrTask;

            if (process.ExitCode != 0)
                throw new InvalidOperationException($"lsblk failed: {error}");

            using var document = JsonDocument.Parse(output);

            var devices = new Dictionary<string, (bool mounted, long? bytes, string? diskPath, string? mountPoint)>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in document.RootElement.GetProperty("blockdevices").EnumerateArray())
                CollectDevices(item, devices);

            var now = DateTimeOffset.UtcNow;
            var result = new List<StorageSummaryDto>();

            foreach (var item in config)
            {
                var found = devices.TryGetValue(item.Key, out var device);
                var powerState = "unknown";

                if (found && !string.IsNullOrWhiteSpace(device.diskPath))
                    powerState = await GetPowerStateAsync(device.diskPath, ct);

                result.Add(new StorageSummaryDto
                {
                    Uuid = item.Key,
                    DisplayName = item.Value.DisplayName,
                    IsConnected = found,
                    IsMounted = found && device.mounted,
                    Device = found ? device.diskPath : null,
                    MountPoint = found ? device.mountPoint : null,
                    PowerState = powerState,
                    TotalBytes = found ? device.bytes : null,
                    UsedBytes = null,
                    LastUpdated = now
                });
            }

            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);

            throw new TimeoutException("lsblk exceeded 5 seconds");
        }
    }

    private static void CollectDevices(JsonElement element, Dictionary<string, (bool mounted, long? bytes, string? diskPath, string? mountPoint)> result, string? parentDiskPath = null)
    {
        static string? GetText(JsonElement node, string key)
        {
            return node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        var type = GetText(element, "type");
        var path = GetText(element, "path");
        var uuid = GetText(element, "uuid");
        var pkname = GetText(element, "pkname");
        var mountPoint = GetText(element, "mountpoint");

        if (type == "disk")
            parentDiskPath = path;

        if (type == "part" && !string.IsNullOrWhiteSpace(pkname))
            parentDiskPath = "/dev/" + pkname;

        if (!string.IsNullOrWhiteSpace(uuid))
        {
            long? bytes = null;

            if (element.TryGetProperty("size", out var size))
            {
                if (size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var numeric))
                    bytes = numeric;
                else if (size.ValueKind == JsonValueKind.String && long.TryParse(size.GetString(), out var parsed))
                    bytes = parsed;
            }

            result[uuid] = (
                mounted: !string.IsNullOrWhiteSpace(mountPoint),
                bytes: bytes,
                diskPath: parentDiskPath,
                mountPoint: mountPoint
            );
        }

        if (element.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in children.EnumerateArray())
                CollectDevices(child, result, parentDiskPath);
        }
    }

    private async Task<string> GetPowerStateAsync(string diskPath, CancellationToken ct)
    {
        if (!Regex.IsMatch(diskPath, @"^/dev/sd[a-z]+$"))
        {
            _logger.LogWarning("Invalid disk path: {DiskPath}", diskPath);
            return "unknown";
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = "/usr/bin/sudo",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add("-n");
        startInfo.ArgumentList.Add("/usr/sbin/hdparm");
        startInfo.ArgumentList.Add("-C");
        startInfo.ArgumentList.Add(diskPath);

        using var process = new Process { StartInfo = startInfo };

        try
        {
            process.Start();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));

            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);

            await process.WaitForExitAsync(timeout.Token);

            var output = await stdoutTask;
            var error = await stderrTask;

            if (process.ExitCode != 0)
            {
                _logger.LogWarning("hdparm failed for {DiskPath}: {Error}", diskPath, error.Trim());
                return "unknown";
            }

            if (output.Contains("standby", StringComparison.OrdinalIgnoreCase))
                return "standby";

            if (output.Contains("active/idle", StringComparison.OrdinalIgnoreCase))
                return "active";

            return "unknown";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);

            _logger.LogWarning("hdparm timed out for {DiskPath}", diskPath);
            return "unknown";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to read power state for {DiskPath}", diskPath);
            return "unknown";
        }
    }
}
