namespace pi_admin_api.Models.Photos
{
    public class PhotoIndexStatus
    {
        public bool IsRunning { get; set; }

        public string Status { get; set; } = "Idle";

        public DateTime? StartedAt { get; set; }

        public DateTime? FinishedAt { get; set; }

        public long ScannedFiles { get; set; }

        public long FoundPhotos { get; set; }

        public long AddedPhotos { get; set; }

        public long UpdatedPhotos { get; set; }

        public long SkippedPhotos { get; set; }

        public long FailedPhotos { get; set; }

        public string? CurrentFile { get; set; }

        public string? Error { get; set; }
    }
}