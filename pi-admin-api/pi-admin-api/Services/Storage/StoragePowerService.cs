using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using pi_admin_api.Models.Storage;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services;

public sealed class StoragePowerService : IStoragePowerService
{
    private const string ScriptPath = "/usr/local/sbin/pi-storage-power";

    private static readonly TimeSpan CommandTimeout =
        TimeSpan.FromMinutes(3);

    private static readonly HashSet<int> AllowedIdleTimeouts =
        new() { 0, 300, 600, 900, 1800, 3600, 7200 };

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    private readonly INasConfigService _nasConfigService;
    private readonly ILogger<StoragePowerService> _logger;

    private readonly SemaphoreSlim _operationLock = new(1, 1);

    public StoragePowerService(
        INasConfigService nasConfigService,
        ILogger<StoragePowerService> logger)
    {
        _nasConfigService = nasConfigService;
        _logger = logger;
    }

    public async Task<StoragePowerSettingsDto> GetAsync(
        string uuid,
        CancellationToken cancellationToken = default)
    {
        var storageUuid = ValidateStorageUuid(uuid);

        return await ExecuteAsync(
            "get",
            storageUuid,
            null,
            cancellationToken);
    }

    public async Task<StoragePowerSettingsDto> UpdateAsync(
        string uuid,
        UpdateStoragePowerSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var storageUuid = ValidateStorageUuid(uuid);

        if (!request.IdleTimeoutSeconds.HasValue ||
            !AllowedIdleTimeouts.Contains(
                request.IdleTimeoutSeconds.Value))
        {
            throw new ArgumentException(
                "Invalid idle timeout.");
        }

        return await ExecuteAsync(
            "set",
            storageUuid,
            request.IdleTimeoutSeconds.Value,
            cancellationToken);
    }

    public Task<StoragePowerSettingsDto> StandbyAsync(
        string uuid,
        CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException(
            "Immediate standby is not implemented yet.");
    }

    private string ValidateStorageUuid(string uuid)
    {
        if (string.IsNullOrWhiteSpace(uuid))
        {
            throw new ArgumentException(
                "Storage UUID is required.");
        }

        var storages = _nasConfigService.GetConfig().Storages;

        var configuredUuid = storages.Keys.FirstOrDefault(key =>
            string.Equals(
                key,
                uuid,
                StringComparison.OrdinalIgnoreCase));

        if (configuredUuid == null)
        {
            throw new KeyNotFoundException(
                "Storage is not configured.");
        }

        return configuredUuid;
    }

    private async Task<StoragePowerSettingsDto> ExecuteAsync(
        string command,
        string uuid,
        int? idleTimeout,
        CancellationToken cancellationToken)
    {
        await _operationLock.WaitAsync(cancellationToken);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var startInfo = new ProcessStartInfo
            {
                FileName = "/usr/bin/sudo",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            startInfo.ArgumentList.Add("-n");
            startInfo.ArgumentList.Add(ScriptPath);
            startInfo.ArgumentList.Add(command);
            startInfo.ArgumentList.Add(uuid);

            if (idleTimeout.HasValue)
            {
                startInfo.ArgumentList.Add(
                    idleTimeout.Value.ToString(
                        CultureInfo.InvariantCulture));
            }

            using var process = new Process
            {
                StartInfo = startInfo
            };

            using var timeout =
                new CancellationTokenSource(CommandTimeout);

            try
            {
                if (!process.Start())
                {
                    throw new InvalidOperationException(
                        "Unable to start storage power helper.");
                }

                var stdoutTask =
                    process.StandardOutput.ReadToEndAsync(
                        timeout.Token);

                var stderrTask =
                    process.StandardError.ReadToEndAsync(
                        timeout.Token);

                await process.WaitForExitAsync(timeout.Token);

                var output = await stdoutTask;
                var error = await stderrTask;

                if (process.ExitCode != 0)
                {
                    _logger.LogError(
                        "Storage power command failed. UUID={Uuid}, " +
                        "Command={Command}, ExitCode={ExitCode}, Error={Error}",
                        uuid,
                        command,
                        process.ExitCode,
                        error.Trim());

                    throw new InvalidOperationException(
                        $"Storage power command failed with exit code " +
                        $"{process.ExitCode}.");
                }

                var result =
                    JsonSerializer.Deserialize<StoragePowerSettingsDto>(
                        output,
                        JsonOptions);

                if (result == null ||
                    !string.Equals(
                        result.Uuid,
                        uuid,
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "Invalid storage power response.");
                }

                _logger.LogDebug(
                    "Storage power command completed. " +
                    "UUID={Uuid}, Command={Command}, State={PowerState}",
                    uuid,
                    command,
                    result.PowerState);

                return result;
            }
            catch (OperationCanceledException)
                when (timeout.IsCancellationRequested)
            {
                _logger.LogError(
                    "Storage power command timed out. " +
                    "UUID={Uuid}, Command={Command}",
                    uuid,
                    command);

                throw new TimeoutException(
                    "Storage power command timed out. " +
                    "Check the current settings before retrying.");
            }
        }
        finally
        {
            _operationLock.Release();
        }
    }
}