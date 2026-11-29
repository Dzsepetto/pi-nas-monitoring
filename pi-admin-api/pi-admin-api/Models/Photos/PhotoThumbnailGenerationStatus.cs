namespace pi_admin_api.Models.Photos
{
    public class PhotoThumbnailGenerationStatus
    {
        public bool IsRunning { get; set; }

        public string Status { get; set; } = "Idle";

        public DateTime? StartedAt { get; set; }

        public DateTime? FinishedAt { get; set; }

        public long TotalPhotos { get; set; }

        public long ProcessedPhotos { get; set; }

        public long GeneratedPhotos { get; set; }

        public long SkippedPhotos { get; set; }

        public long FailedPhotos { get; set; }

        public double ProgressPercent { get; set; }

        public double PhotosPerSecond { get; set; }

        public double? EstimatedRemainingSeconds { get; set; }

        public string? Error { get; set; }
    }
}