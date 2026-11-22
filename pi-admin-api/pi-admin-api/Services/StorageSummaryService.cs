
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using pi_admin_api.Models.Storage;

namespace pi_admin_api.Services;

public sealed class StorageSummaryService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SpaceCacheDuration = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly ILogger<StorageSummaryService> _logger;

    private readonly Dictionary<string, (long usedBytes, DateTimeOffset updatedAt)> _spaceCache = new(StringComparer.OrdinalIgnoreCase);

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

        var config = JsonSerializer.Deserialize<Dictionary<string, StorageConfigItem>>(configJson, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? new Dictionary<string, StorageConfigItem>();

        var startInfo = new ProcessStartInfo("lsblk")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in new[] { "-b", "-J", "-o", "UUID,SIZE,TYPE,MOUNTPOINT,PATH,PKNAME" })
            startInfo.ArgumentList.Add(arg);

        var output = await RunProcessAsync(startInfo, TimeSpan.FromSeconds(5), ct);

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

            long? usedBytes = null;

            if (found && device.mounted && !string.IsNullOrWhiteSpace(device.mountPoint))
            {
                var hasCachedSpace = _spaceCache.TryGetValue(item.Key, out var cachedSpace);

                if (powerState == "active")
                {
                    var shouldRefresh = !hasCachedSpace || now - cachedSpace.updatedAt >= SpaceCacheDuration;

                    if (shouldRefresh)
                    {
                        var freshUsedBytes = await GetUsedBytesAsync(device.mountPoint, ct);

                        if (freshUsedBytes.HasValue)
                        {
                            _spaceCache[item.Key] = (freshUsedBytes.Value, DateTimeOffset.UtcNow);
                            usedBytes = freshUsedBytes.Value;
                        }
                    }
                }

                if (!usedBytes.HasValue && _spaceCache.TryGetValue(item.Key, out var lastKnownSpace))
                    usedBytes = lastKnownSpace.usedBytes;
            }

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
                UsedBytes = usedBytes,
                LastUpdated = now
            });
        }

        return result;
    }

    private static void CollectDevices(JsonElement element, Dictionary<string, (bool mounted, long? bytes, string? diskPath, string? mountPoint)> result, string? parentDiskPath = null)
    {
        static string? GetText(JsonElement node, string key)
        {
            return node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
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
