using pi_admin_api.Models.Photos;
using pi_admin_api.Models.Configuration;
using pi_admin_api.Services.Interfaces;
using pi_admin_api.Repositories.Interfaces;
using System.Threading.Channels;

namespace pi_admin_api.Services
{
    public class PhotoWatcherService : BackgroundService, IPhotoWatcherService
    {
        private readonly IPhotoPendingChangeRepository _repository;
        private readonly ILogger<PhotoWatcherService> _logger;
        private readonly INasConfigService _nasConfigService;
        private readonly IStorageGuard _storageGuard;
        private PhotoLibraryConfig? _activeConfig;
        private string? _mountPath;
        private string? _device;
        private DateTime _nextStorageCheck = DateTime.MinValue;
        private readonly SemaphoreSlim _flushLock = new(1, 1);

        private FileSystemWatcher? _watcher;
        private int _restartWatcherRequired;
        private int _requiresFullScan;

        private readonly Channel<PhotoPendingChange> _changes = Channel.CreateBounded<PhotoPendingChange>(
            new BoundedChannelOptions(10000)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait
            });

        private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg",
            ".jpeg",
            ".png",
            ".webp",
            ".gif",
            ".heic",
            ".heif",
            ".bmp",
            ".tiff",
            ".tif"
        };

        public PhotoWatcherService(IPhotoPendingChangeRepository repository, INasConfigService nasConfigService, IStorageGuard storageGuard, ILogger<PhotoWatcherService> logger)
        {
            _repository = repository;
            _logger = logger;
            _nasConfigService = nasConfigService;
            _storageGuard = storageGuard;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _repository.RequireFullScan("API restarted");

            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    if (Interlocked.Exchange(ref _restartWatcherRequired, 0) == 1)
                    {
                        StopWatcher();
                        _nextStorageCheck = DateTime.MinValue;
                    }

                    await RefreshWatcherAsync(stoppingToken);
                    await ProcessChangesAsync(stoppingToken);
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Photo watcher stopped unexpectedly");
                throw;
            }
            finally
            {
                StopWatcher();
            }
        }

        private async Task RefreshWatcherAsync(CancellationToken stoppingToken)
        {
            var config = _nasConfigService.GetPhotoConfig();
            _activeConfig ??= config;

            // A different library requires an explicit index migration first.
            if (!string.Equals(config.StorageUuid, _activeConfig.StorageUuid, StringComparison.OrdinalIgnoreCase) || config.RelativePath != _activeConfig.RelativePath)
            {
                if (_watcher != null)
                {
                    StopWatcher();
                    _repository.RequireFullScan("Photo library configuration changed");
                    _logger.LogWarning("Photo watcher stopped: library change requires index migration");
                }
                return;
            }

            if (!config.Enabled || !config.WatcherEnabled)
            {
                if (_watcher != null)
                {
                    StopWatcher();
                    _repository.RequireFullScan("Photo watcher disabled");
                }
                _nextStorageCheck = DateTime.MinValue;
                return;
            }

            if (DateTime.UtcNow < _nextStorageCheck)
                return;

            _nextStorageCheck = DateTime.UtcNow.AddSeconds(30);

            if (_watcher != null)
            {
                var storage = await _storageGuard.CheckStorageAsync(config.StorageUuid, stoppingToken);
                if (storage.IsAvailable && storage.MountPath == _mountPath && storage.Device == _device)
                    return;

                StopWatcher();
                _repository.RequireFullScan("Photo storage mount changed or became unavailable");
            }

            var result = await _storageGuard.ResolvePathAsync(config.StorageUuid, config.RelativePath, stoppingToken);
            if (!result.IsAvailable || result.ResolvedPath == null)
            {
                _repository.RequireFullScan("Photo storage unavailable");
                _logger.LogWarning("Photo watcher waiting for storage: {Error}", result.ErrorMessage);
                return;
            }

            _repository.RequireFullScan("Photo watcher started or restarted");
            _mountPath = result.MountPath;
            _device = result.Device;
            TryStartWatcher(result.ResolvedPath);
        }

        private void TryStartWatcher(string rootPath)
        {
            try
            {
                _watcher = new FileSystemWatcher(rootPath)
                {
                    IncludeSubdirectories = true,
                    Filter = "*",
                    NotifyFilter = NotifyFilters.FileName |
                                   NotifyFilters.DirectoryName |
                                   NotifyFilters.LastWrite |
                                   NotifyFilters.Size
                };

                _watcher.Created += OnCreated;
                _watcher.Changed += OnChanged;
                _watcher.Deleted += OnDeleted;
                _watcher.Renamed += OnRenamed;
                _watcher.Error += OnError;

                _watcher.EnableRaisingEvents = true;

                _logger.LogInformation("Photo watcher started: {RootPath}", rootPath);
            }
            catch (Exception ex)
            {
                StopWatcher();

                _repository.RequireFullScan("Failed to start photo watcher");
                _logger.LogWarning(ex, "Failed to start photo watcher");
            }
        }

        private void OnCreated(object sender, FileSystemEventArgs e)
        {
            if (Directory.Exists(e.FullPath))
            {
                MarkFullScanRequired();
                return;
            }

            QueueChange(sender, e.FullPath, PhotoChangeType.Created);
        }

        private void OnChanged(object sender, FileSystemEventArgs e)
        {
            QueueChange(sender, e.FullPath, PhotoChangeType.Changed);
        }

        private void OnDeleted(object sender, FileSystemEventArgs e)
        {
            if (!IsSupportedPhoto(e.FullPath))
            {
                MarkFullScanRequired();
                return;
            }

            QueueChange(sender, e.FullPath, PhotoChangeType.Deleted);
        }

        private void OnRenamed(object sender, RenamedEventArgs e)
        {
            if (Directory.Exists(e.FullPath) || !IsSupportedPhoto(e.OldFullPath))
                MarkFullScanRequired();

            QueueChange(sender, e.OldFullPath, PhotoChangeType.Deleted);
            QueueChange(sender, e.FullPath, PhotoChangeType.Created);
        }

        private void OnError(object sender, ErrorEventArgs e)
        {
            _logger.LogWarning(e.GetException(), "Photo watcher error");

            MarkFullScanRequired();
        }

        private void QueueChange(object sender, string fullPath, PhotoChangeType changeType)
        {
            if (sender is not FileSystemWatcher watcher || !ReferenceEquals(watcher, _watcher) || !IsSupportedPhoto(fullPath))
                return;

            var relativePath = Path.GetRelativePath(watcher.Path, fullPath).Replace('\\', '/');

            if (relativePath == ".." || relativePath.StartsWith("../") || Path.IsPathRooted(relativePath))
                return;

            var change = new PhotoPendingChange
            {
                RelativePath = relativePath,
                ChangeType = changeType,
                DetectedAt = DateTime.UtcNow
            };

            if (!_changes.Writer.TryWrite(change))
                MarkFullScanRequired();
        }

        private async Task ProcessChangesAsync(CancellationToken stoppingToken)
        {
            await _flushLock.WaitAsync(stoppingToken);

            try
            {
                var pending = new Dictionary<string, PhotoPendingChange>(StringComparer.Ordinal);

                for (var i = 0; i < 10000 && _changes.Reader.TryRead(out var change); i++)
                {
                    pending[change.RelativePath] = change;
                }

                foreach (var change in pending.Values)
                { 
                    try
                    {
                        _repository.Upsert(change.RelativePath, change.ChangeType);
                    }
                    catch (Exception ex)
                    {
                        MarkFullScanRequired();

                        _logger.LogError(ex, "Failed to save photo change: {RelativePath}", change.RelativePath);
                    }
                }

                if (Interlocked.Exchange(ref _requiresFullScan, 0) == 1)
                {
                    try
                    {
                        _repository.RequireFullScan("Watcher error or directory structure changed");
                    }
                    catch
                    {
                        Interlocked.Exchange(ref _requiresFullScan, 1);
                        throw;
                    }
                }

                if (pending.Count > 0)
                    _logger.LogInformation("Processed {Count} photo changes", pending.Count);
            }
            finally
            {
                _flushLock.Release();
            }
        }

        public async Task FlushPendingChangesAsync(CancellationToken cancellationToken = default)
        {
            await ProcessChangesAsync(cancellationToken);
        }

        private static bool IsSupportedPhoto(string path)
        {
            return SupportedExtensions.Contains(Path.GetExtension(path));
        }

        private void MarkFullScanRequired()
        {
            Interlocked.Exchange(ref _requiresFullScan, 1);
            Interlocked.Exchange(ref _restartWatcherRequired, 1);
        }

        private void StopWatcher()
        {
            if (_watcher == null)
                return;

            _watcher.EnableRaisingEvents = false;

            _watcher.Created -= OnCreated;
            _watcher.Changed -= OnChanged;
            _watcher.Deleted -= OnDeleted;
            _watcher.Renamed -= OnRenamed;
            _watcher.Error -= OnError;

            _watcher.Dispose();
            _watcher = null;
        }
    }
}