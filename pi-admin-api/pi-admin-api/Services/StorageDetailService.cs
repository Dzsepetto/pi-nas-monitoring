
using pi_admin_api.Models.Storage;

namespace pi_admin_api.Services;

public sealed class StorageDetailService
{
    private readonly StorageSummaryService _summaryService;
    private readonly DiskDiagnosticsCache _diagnosticsCache;

    public StorageDetailService(StorageSummaryService summaryService, DiskDiagnosticsCache diagnosticsCache)
    {
        _summaryService = summaryService;
        _diagnosticsCache = diagnosticsCache;
    }

    public async Task<List<StorageDetailDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var summaries = await _summaryService.GetSummaryAsync(cancellationToken);
        var diagnostics = _diagnosticsCache.GetSnapshot();

        var result = new List<StorageDetailDto>();

        foreach (var drive in summaries)
        {
            var disk = diagnostics.Data?.Disks?.FirstOrDefault(x =>
                drive.IsConnected &&
                !string.IsNullOrWhiteSpace(drive.Device) &&
                string.Equals(x.Device, drive.Device, StringComparison.OrdinalIgnoreCase));

            var usedPercent = drive.TotalBytes > 0 && drive.UsedBytes.HasValue
                ? Math.Round((double)drive.UsedBytes.Value / drive.TotalBytes.Value * 100, 2)
                : (double?)null;

            var freeBytes = drive.TotalBytes.HasValue && drive.UsedBytes.HasValue
                ? Math.Max(0, drive.TotalBytes.Value - drive.UsedBytes.Value)
                : (long?)null;

            result.Add(new StorageDetailDto
            {
                Uuid = drive.Uuid,
                DisplayName = drive.DisplayName,

                IsConnected = drive.IsConnected,
                IsMounted = drive.IsMounted,

                Device = drive.Device,
                MountPoint = drive.MountPoint,
                PowerState = drive.PowerState,

                TotalBytes = drive.TotalBytes,
                UsedBytes = drive.UsedBytes,

                TotalText = FormatBytes(drive.TotalBytes),
                UsedText = FormatBytes(drive.UsedBytes),
                FreeText = FormatBytes(freeBytes),
                UsedPercent = usedPercent,

                HealthPercent = disk?.HealthPercent,
                TemperatureC = disk?.TemperatureC,
                PowerOnHours = disk?.PowerOnHours,

                Model = disk?.Model,
                SerialNumber = disk?.SerialNumber,
                Interface = disk?.Interface,

                DiagnosticsLastUpdated = disk is not null ? diagnostics.LastUpdated : null,
                DiagnosticsIsFresh = disk is not null && diagnostics.IsFresh,
                DiagnosticsLastError = diagnostics.LastError
            });
        }

        return result;
    }

    public async Task<StorageDetailDto?> GetByUuidAsync(string uuid, CancellationToken cancellationToken = default)
    {
        var drives = await GetAllAsync(cancellationToken);

        return drives.FirstOrDefault(x => string.Equals(x.Uuid, uuid, StringComparison.OrdinalIgnoreCase));
    }

    private static string? FormatBytes(long? bytes)
    {
        if (!bytes.HasValue)
            return null;

        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];

        double value = bytes.Value;
        var index = 0;

        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }

        return $"{value:0.##} {units[index]}";
    }
}
