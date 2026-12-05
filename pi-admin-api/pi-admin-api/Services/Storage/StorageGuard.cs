using System.Diagnostics;
using System.Text.Json;
using pi_admin_api.Models.Storage;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class StorageGuard : IStorageGuard
    {
        private readonly INasConfigService _nasConfigService;
        private readonly ILogger<StorageGuard> _logger;

        public StorageGuard(INasConfigService nasConfigService, ILogger<StorageGuard> logger)
        {
            _nasConfigService = nasConfigService;
            _logger = logger;
        }

        public async Task<StorageGuardResult> CheckStorageAsync(string uuid, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(uuid))
                return Failure(uuid, "Storage UUID is missing.");

            if (!OperatingSystem.IsLinux())
                return Failure(uuid, "Storage validation is only supported on Linux.");

            try
            {
                var output = await RunFindMountAsync(cancellationToken);

                using var document = JsonDocument.Parse(output);

                if (!document.RootElement.TryGetProperty("filesystems", out var filesystems) || filesystems.ValueKind != JsonValueKind.Array)
                    return Failure(uuid, "Unable to read mounted filesystems.");

                var matches = new List<StorageGuardResult>();

                foreach (var filesystem in filesystems.EnumerateArray())
                {
                    var mountedUuid = GetString(filesystem, "uuid");

                    if (!string.Equals(mountedUuid, uuid, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var mountPath = GetString(filesystem, "target");
                    var device = GetString(filesystem, "source");
                    var filesystemRoot = GetString(filesystem, "fsroot");

                    if (string.IsNullOrWhiteSpace(mountPath) || !Path.IsPathFullyQualified(mountPath))
                        continue;

                    if (filesystemRoot != "/")
                        continue;

                    matches.Add(new StorageGuardResult
                    {
                        IsAvailable = true,
                        StorageUuid = uuid,
                        Device = device,
                        MountPath = Path.GetFullPath(mountPath)
                    });
                }

                if (matches.Count == 0)
                    return Failure(uuid, "Storage is not mounted.");

                if (matches.Count > 1)
                    return Failure(uuid, "Multiple mount points found for the same storage UUID.");

                return matches[0];
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Storage validation failed for UUID: {Uuid}", uuid);
                return Failure(uuid, "Unable to validate storage.");
            }
        }

        public async Task<StorageGuardResult> ResolvePathAsync(string uuid, string relativePath, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
                return Failure(uuid, "Relative path is missing.");

            var normalizedPath = relativePath.Replace('\\', '/');

            if (Path.IsPathRooted(normalizedPath) || normalizedPath.Contains(':') || normalizedPath.Contains('\0'))
                return Failure(uuid, "Invalid relative path.");

            var segments = normalizedPath.Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length == 0 || segments.Any(segment => segment == "." || segment == ".."))
                return Failure(uuid, "Invalid relative path segments.");

            var result = await CheckStorageAsync(uuid, cancellationToken);

            if (!result.IsAvailable || result.MountPath == null)
                return result;

            try
            {
                var currentPath = result.MountPath;

                foreach (var segment in segments)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    currentPath = Path.Combine(currentPath, segment);

                    var directory = new DirectoryInfo(currentPath);

                    if (!directory.Exists)
                        return Failure(uuid, "Configured directory does not exist.");

                    if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                        return Failure(uuid, "Symbolic links are not allowed in storage paths.");
                }

                var resolvedPath = Path.GetFullPath(currentPath);
                var mountPrefix = Path.TrimEndingDirectorySeparator(result.MountPath);

                if (!mountPrefix.EndsWith(Path.DirectorySeparatorChar))
                    mountPrefix += Path.DirectorySeparatorChar;

                if (!resolvedPath.StartsWith(mountPrefix, StringComparison.Ordinal))
                    return Failure(uuid, "Resolved path is outside the storage mount point.");

                var mountedTarget = await RunFindMountAsync(cancellationToken, resolvedPath);

                using var document = JsonDocument.Parse(mountedTarget);

                if (!document.RootElement.TryGetProperty("filesystems", out var filesystems) || filesystems.ValueKind != JsonValueKind.Array || filesystems.GetArrayLength() != 1)
                    return Failure(uuid, "Unable to validate the resolved filesystem.");

                var filesystem = filesystems[0];
                var actualUuid = GetString(filesystem, "uuid");
                var actualMountPath = GetString(filesystem, "target");

                if (!string.Equals(actualUuid, uuid, StringComparison.OrdinalIgnoreCase) || actualMountPath != result.MountPath)
                    return Failure(uuid, "Resolved directory belongs to a different mount.");

                result.ResolvedPath = resolvedPath;

                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Unable to resolve storage path for UUID: {Uuid}", uuid);
                return Failure(uuid, "Unable to resolve storage path.");
            }
        }

        public async Task<StorageGuardResult> CheckPhotoStorageAsync(CancellationToken cancellationToken = default)
        {
            var config = _nasConfigService.GetPhotoConfig();

            if (!config.Enabled)
                return Failure(config.StorageUuid, "Photo library is disabled.");

            return await ResolvePathAsync(config.StorageUuid, config.RelativePath, cancellationToken);
        }

        private static async Task<string> RunFindMountAsync(CancellationToken cancellationToken, string? targetPath = null)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "/usr/bin/findmnt",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            startInfo.ArgumentList.Add("--json");
            startInfo.ArgumentList.Add("--list");
            startInfo.ArgumentList.Add("--output");
            startInfo.ArgumentList.Add("SOURCE,UUID,TARGET,FSROOT");

            if (targetPath != null)
            {
                startInfo.ArgumentList.Add("--target");
                startInfo.ArgumentList.Add(targetPath);
            }

            using var process = new Process { StartInfo = startInfo };

            if (!process.Start())
                throw new InvalidOperationException("Unable to start findmnt.");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            timeout.CancelAfter(TimeSpan.FromSeconds(5));

            try
            {
                var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);

                await process.WaitForExitAsync(timeout.Token);

                var output = await outputTask;
                var error = await errorTask;

                if (process.ExitCode != 0)
                    throw new InvalidOperationException($"findmnt failed: {error}");

                return output;
            }
            catch
            {
                if (!process.HasExited)
                    process.Kill(true);

                throw;
            }
        }

        private static string? GetString(JsonElement element, string propertyName)
        {
            if (!element.TryGetProperty(propertyName, out var property))
                return null;

            return property.ValueKind == JsonValueKind.String ? property.GetString() : null;
        }

        private static StorageGuardResult Failure(string? uuid, string message)
        {
            return new StorageGuardResult
            {
                IsAvailable = false,
                StorageUuid = uuid ?? string.Empty,
                ErrorMessage = message
            };
        }
    }
}