
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using pi_admin_api.Models.HDSentinel;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services;

public sealed class HDSentinelService : IHDSentinelService
{
    private const string HdSentinelPath = "/hdsentinel/HDSentinel-armv8";
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(180);

    private readonly StorageSummaryService _summaryService;
    private readonly ILogger<HDSentinelService> _logger;

    public HDSentinelService(StorageSummaryService summaryService, ILogger<HDSentinelService> logger)
    {
        _summaryService = summaryService;
        _logger = logger;
    }

    public async Task<HdSentinelStatusResponse> GetDiskStatusAsync(CancellationToken cancellationToken = default)
    {
        var summaries = await _summaryService.GetSummaryAsync(cancellationToken);

        var devices = summaries
            .Where(x => x.IsConnected && x.IsMounted && !string.IsNullOrWhiteSpace(x.Device))
            .Select(x => x.Device!)
            .Where(x => Regex.IsMatch(x, @"^/dev/sd[a-z]+$"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (devices.Length == 0)
            throw new InvalidOperationException("No configured storage devices available for diagnostics.");

        var output = await RunHdSentinelAsync(devices, cancellationToken);
        var response = new HdSentinelStatusResponse();

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();

            if (!trimmed.StartsWith("/dev/", StringComparison.Ordinal))
                continue;

            var disk = ParseSolidLine(trimmed);

            if (disk is null)
            {
                _logger.LogWarning("Unable to parse HDSentinel output line.");
                continue;
            }

            if (devices.Contains(disk.Device, StringComparer.OrdinalIgnoreCase))
            {
                disk.StorageUuids = summaries
                    .Where(x =>
                        x.IsConnected &&
                        x.IsMounted &&
                        string.Equals(
                            x.Device,
                            disk.Device,
                            StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(x.Uuid) &&
                        !x.Uuid.StartsWith("device-", StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.Uuid)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                response.Disks.Add(disk);
            }
        }

        if (response.Disks.Count != devices.Length)
            throw new InvalidOperationException($"HDSentinel returned {response.Disks.Count} valid disks, expected {devices.Length}.");

        if (response.Disks.Select(x => x.Device).Distinct(StringComparer.OrdinalIgnoreCase).Count() != devices.Length)
            throw new InvalidOperationException("HDSentinel returned duplicate disk entries.");

        return response;
    }

    private async Task<string> RunHdSentinelAsync(string[] devices, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "/usr/bin/sudo",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add("-n");
        startInfo.ArgumentList.Add(HdSentinelPath);
        startInfo.ArgumentList.Add("-onlydevs");
        startInfo.ArgumentList.Add(string.Join(",", devices));
        startInfo.ArgumentList.Add("-solidi");

        using var process = new Process { StartInfo = startInfo };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ScanTimeout);

        try
        {
            process.Start();

            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);

            await process.WaitForExitAsync(timeout.Token);

            var output = await stdoutTask;
            var error = await stderrTask;

            if (process.ExitCode != 0)
                throw new InvalidOperationException($"HDSentinel exited with code {process.ExitCode}: {error.Trim()}");

            return output;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            KillProcess(process);
            throw new TimeoutException($"HDSentinel exceeded the {ScanTimeout.TotalSeconds:0} second timeout.");
        }
        catch (OperationCanceledException)
        {
            KillProcess(process);
            throw;
        }
        catch
        {
            KillProcess(process);
            throw;
        }
    }

    private static void KillProcess(Process process)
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

    private static HdSentinelDiskDto? ParseSolidLine(string line)
    {
        var match = Regex.Match(line, @"^(?<device>/dev/\S+)\s+(?<temp>-?\d+)\s+(?<health>-?\d+)\s+(?<hours>\d+)\s+(?<rest>.+)$");

        if (!match.Success)
            return null;

        var restParts = match.Groups["rest"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (restParts.Length < 4)
            return null;

        if (!int.TryParse(match.Groups["temp"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var temperature))
            return null;

        if (!int.TryParse(match.Groups["health"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var health))
            return null;

        if (!int.TryParse(match.Groups["hours"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours))
            return null;

        if (!long.TryParse(restParts[^2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sizeMb))
            return null;

        if (health < 0 || health > 100 || sizeMb <= 0)
            return null;

        return new HdSentinelDiskDto
        {
            Device = match.Groups["device"].Value,
            TemperatureC = temperature,
            HealthPercent = health,
            PowerOnHours = hours,
            Model = string.Join(" ", restParts.Take(restParts.Length - 3)),
            SerialNumber = restParts[^3],
            SizeMb = sizeMb,
            Interface = restParts[^1]
        };
    }
}
