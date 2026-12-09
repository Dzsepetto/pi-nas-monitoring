namespace pi_admin_api.Models.Photos
{
    public class PhotoSyncStatus
    {
        public bool IsRunning { get; set; }
        public string Status { get; set; } = "Idle";
        public string? Mode { get; set; }

        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }

        public long TotalChanges { get; set; }
        public long ProcessedChanges { get; set; }

        public long AddedPhotos { get; set; }
        public long UpdatedPhotos { get; set; }
        public long DeletedPhotos { get; set; }
        public long SkippedPhotos { get; set; }
        public long FailedPhotos { get; set; }

        public long GeneratedThumbnails { get; set; }
        public long GeneratedPreviews { get; set; }
        public long FailedThumbnails { get; set; }
        public long FailedPreviews { get; set; }
        public long DeletedCacheFiles { get; set; }

        public string CacheScanStatus { get; set; } = "NotStarted";
        public string? CacheScanError { get; set; }
        public long OrphanedCacheFiles { get; set; }
        public long OrphanedCacheBytes { get; set; }

        public int PendingChanges { get; set; }

        public bool RequiresFullScan { get; set; }
        public string? FullScanReason { get; set; }

        public DateTime? LastSyncAt { get; set; }
        public DateTime? LastFullScanAt { get; set; }

        public string? CurrentFile { get; set; }
        public string? Error { get; set; }
    }
}
