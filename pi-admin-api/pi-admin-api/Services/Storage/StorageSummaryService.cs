using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using pi_admin_api.Models.Storage;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services;

public sealed class StorageSummaryService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SpaceCacheDuration = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly ILogger<StorageSummaryService> _logger;
    private readonly INasConfigService _nasConfigService;

    private readonly Dictionary<string, (long usedBytes, DateTimeOffset updatedAt)> _spaceCache = new(StringComparer.OrdinalIgnoreCase);

    private List<StorageSummaryDto>? _cached;
    private DateTimeOffset _expiresAt;
    private DateTimeOffset _lastCollectedAt;

    public StorageSummaryService(ILogger<StorageSummaryService> logger, INasConfigService nasConfigService)
    {
        _logger = logger;
        _nasConfigService = nasConfigService;
    }

    public async Task<List<StorageSummaryDto>> GetSummaryAsync(CancellationToken cancellationToken)
    {
        if (_cached is not null && DateTimeOffset.UtcNow < _expiresAt)
            return ApplyConfiguration(_cached);

        await _refreshLock.WaitAsync(cancellationToken);

        try
        {
            if (_cached is not null && DateTimeOffset.UtcNow < _expiresAt)
                return ApplyConfiguration(_cached);

            try
            {
                var fresh = await CollectAsync(cancellationToken);

                _lastCollectedAt = DateTimeOffset.UtcNow;
                _cached = fresh;
                _expiresAt = DateTimeOffset.UtcNow.Add(CacheDuration);

                return ApplyConfiguration(fresh);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Failed to refresh storage summary");

                if (_cached is not null)
                {
                    _expiresAt = DateTimeOffset.UtcNow.AddSeconds(5);
                    return ApplyConfiguration(_cached);
                }

                throw;
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private List<StorageSummaryDto> ApplyConfiguration(List<StorageSummaryDto> summaries)
    {
        var config = _nasConfigService.GetConfig().Storages;
        var result = new List<StorageSummaryDto>();
        var detectedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var drive in summaries)
        {
            detectedIds.Add(drive.Uuid);
            config.TryGetValue(drive.Uuid, out var settings);

            if (settings?.Visible == false)
                continue;

            result.Add(new StorageSummaryDto
            {
                Uuid = drive.Uuid,
                DisplayName = string.IsNullOrWhiteSpace(settings?.DisplayName) ? drive.DisplayName : settings.DisplayName,
                IsConnected = drive.IsConnected,
                IsMounted = drive.IsMounted,
                Device = drive.Device,
                MountPoint = drive.MountPoint,
                PowerState = drive.PowerState,
                TotalBytes = drive.TotalBytes,
                UsedBytes = drive.UsedBytes,
                LastUpdated = drive.LastUpdated
            });
        }

        foreach (var entry in config)
        {
            if (!entry.Value.Visible || detectedIds.Contains(entry.Key))
                continue;

            result.Add(new StorageSummaryDto
            {
                Uuid = entry.Key,
                DisplayName = string.IsNullOrWhiteSpace(entry.Value.DisplayName) ? entry.Key : entry.Value.DisplayName,
                IsConnected = false,
                IsMounted = false,
                PowerState = "unknown",
                LastUpdated = _lastCollectedAt
            });
        }

        return result.OrderBy(drive => config.TryGetValue(drive.Uuid, out var settings) ? settings.SortOrder : int.MaxValue).ThenBy(drive => drive.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(drive => drive.Uuid, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private sealed record BlockDevice(string Path, string? Uuid, string? Label,
        string? Model, string? Type, string? DiskPath, string? MountPoint, long? Bytes, string? FileSystem, string? PartitionType);

    private async Task<List<StorageSummaryDto>> CollectAsync(CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo("lsblk")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in new[] { "-b", "-J", "--tree", "-o",
            "NAME,PATH,UUID,LABEL,MODEL,SIZE,TYPE,MOUNTPOINT,PKNAME,FSTYPE,PARTTYPE" })
            startInfo.ArgumentList.Add(arg);

        var output = await RunProcessAsync(startInfo, TimeSpan.FromSeconds(5), ct);
        using var document = JsonDocument.Parse(output);
        var devices = new Dictionary<string, BlockDevice>(StringComparer.Ordinal);

        foreach (var item in document.RootElement.GetProperty("blockdevices").EnumerateArray())
            CollectDevices(item, devices);

        var now = DateTimeOffset.UtcNow;
        var result = new List<StorageSummaryDto>();
        var powerStates = new Dictionary<string, string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var uuidCounts = devices.Values.Where(d => !string.IsNullOrWhiteSpace(d.Uuid))
            .GroupBy(d => d.Uuid!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        foreach (var device in devices.Values.Where(IsDataStorage).OrderBy(d => d.Path, StringComparer.Ordinal))
        {
            // Preserve filesystem UUIDs; use a URL-safe device ID when absent or duplicated.
            var id = !string.IsNullOrWhiteSpace(device.Uuid) && uuidCounts[device.Uuid] == 1
                ? device.Uuid : "device-" + Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(device.Path));
            if (!ids.Add(id))
                continue;

            var powerState = "unknown";
            if (device.DiskPath is not null && Regex.IsMatch(device.DiskPath, @"^/dev/sd[a-z]+$"))
            {
                if (!powerStates.TryGetValue(device.DiskPath, out powerState))
                {
                    powerState = await GetPowerStateAsync(device.DiskPath, ct);
                    powerStates[device.DiskPath] = powerState;
                }
            }

            var mounted = !string.IsNullOrWhiteSpace(device.MountPoint) &&
                        Path.IsPathFullyQualified(device.MountPoint);

            var isPowerManagedDisk = device.DiskPath is not null &&
                Regex.IsMatch(device.DiskPath, @"^/dev/sd[a-z]+$");

            long? usedBytes = null;

            if (mounted)
            {
                var cacheKey = id + "|" + device.MountPoint;

                var hasCachedSpace = _spaceCache.TryGetValue(
                    cacheKey,
                    out var cachedSpace);

                if ((!isPowerManagedDisk || powerState == "active") &&
                    (!hasCachedSpace ||
                    now - cachedSpace.updatedAt >= SpaceCacheDuration))
                {
                    var fresh = await GetUsedBytesAsync(
                        device.MountPoint!, ct);

                    if (fresh.HasValue)
                    {
                        _spaceCache[cacheKey] =
                            (fresh.Value, DateTimeOffset.UtcNow);
                    }
                }

                if (_spaceCache.TryGetValue(
                    cacheKey, out var lastKnownSpace))
                {
                    usedBytes = lastKnownSpace.usedBytes;
                }
            }

            result.Add(new StorageSummaryDto
            {
                Uuid = id,
                DisplayName = device.Label ?? device.Model ?? device.Path,
                IsConnected = true,
                IsMounted = mounted,
                Device = device.DiskPath ?? device.Path,
                MountPoint = mounted ? device.MountPoint : null,
                PowerState = powerState,
                TotalBytes = device.Bytes,
                UsedBytes = usedBytes,
                LastUpdated = now
            });
            }

            return result;
            }

    private static void CollectDevices(JsonElement element,
        Dictionary<string, BlockDevice> result, string? parentDiskPath = null)
    {
        static string? GetText(JsonElement node, string key)
        {
            if (!node.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String)
                return null;
            var text = value.GetString()?.Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        var path = GetText(element, "path");
        var type = GetText(element, "type");
        if (type == "disk")
            parentDiskPath = path;

        long? bytes = null;
        if (element.TryGetProperty("size", out var size))
        {
            if (size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var numeric))
                bytes = numeric;
            else if (size.ValueKind == JsonValueKind.String && long.TryParse(size.GetString(), out var parsed))
                bytes = parsed;
        }

        if (path is not null)
        {
            var diskPath = type is "disk" or "part" ? parentDiskPath : path;
            result.TryAdd(path, new BlockDevice(path, GetText(element, "uuid"),
                GetText(element, "label"), GetText(element, "model"), type,
                diskPath, GetText(element, "mountpoint"), bytes, GetText(element, "fstype"), GetText(element, "parttype")));
        }

        if (element.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            foreach (var child in children.EnumerateArray())
                CollectDevices(child, result, parentDiskPath);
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

        try
        {
            var output = await RunProcessAsync(startInfo, TimeSpan.FromSeconds(5), ct);

            if (output.Contains("standby", StringComparison.OrdinalIgnoreCase))
                return "standby";

            if (output.Contains("active/idle", StringComparison.OrdinalIgnoreCase))
                return "active";

            return "unknown";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read power state for {DiskPath}", diskPath);
            return "unknown";
        }
    }

    private async Task<long?> GetUsedBytesAsync(string mountPoint, CancellationToken ct)
    {
        if (!Path.IsPathFullyQualified(mountPoint))
            return null;

        var startInfo = new ProcessStartInfo
        {
            FileName = "/usr/bin/df",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add("-B1");
        startInfo.ArgumentList.Add("--output=used");
        startInfo.ArgumentList.Add("--");
        startInfo.ArgumentList.Add(mountPoint);

        try
        {
            var output = await RunProcessAsync(startInfo, TimeSpan.FromSeconds(5), ct);

            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (lines.Length < 2)
                throw new InvalidOperationException("df returned no usage data.");

            var value = lines[^1];

            if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var usedBytes) || usedBytes < 0)
                throw new InvalidOperationException($"Invalid df used bytes value: {value}");

            _logger.LogInformation("Storage usage refreshed for {MountPoint}: {UsedBytes} bytes", mountPoint, usedBytes);

            return usedBytes;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read storage usage for {MountPoint}", mountPoint);
            return null;
        }
    }

    private static async Task<string> RunProcessAsync(ProcessStartInfo startInfo, TimeSpan timeoutDuration, CancellationToken ct)
    {
        using var process = new Process { StartInfo = startInfo };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutDuration);

        try
        {
            if (!process.Start())
                throw new InvalidOperationException($"Failed to start {startInfo.FileName}");

            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);

            await process.WaitForExitAsync(timeout.Token);

            var output = await stdoutTask;
            var error = await stderrTask;

            if (process.ExitCode != 0)
                throw new InvalidOperationException($"{startInfo.FileName} failed with exit code {process.ExitCode}: {error.Trim()}");

            return output;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            TryKill(process);
            throw new TimeoutException($"{startInfo.FileName} exceeded {timeoutDuration.TotalSeconds:0} seconds");
        }
        catch
        {
            TryKill(process);
            throw;
        }
    }
    private static bool IsDataStorage(BlockDevice device)
    {
        if (device.Type is not ("disk" or "part"))
            return false;

        if (device.MountPoint is "/boot" or "/boot/firmware")
            return false;

        if (device.PartitionType?.ToLowerInvariant() is "c12a7328-f81f-11d2-ba4b-00a0c93ec93b" or "21686148-6449-6e6f-744e-656564454649" or "0xef")
            return false;

        if (device.Label?.Equals("bootfs", StringComparison.OrdinalIgnoreCase) == true && device.FileSystem?.Equals("vfat", StringComparison.OrdinalIgnoreCase) == true)
            return false;

        return device.FileSystem?.ToLowerInvariant() is "ntfs" or "ext4" or "ext3" or "ext2" or "exfat" or "vfat" or "btrfs" or "xfs" or "f2fs";
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}
