namespace pi_admin_api.Models.Photos
{
    public class PhotoCacheCleanupResult
    {
        public bool DryRun { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }

        public long ScannedFiles { get; set; }
        public long ReferencedFiles { get; set; }
        public long OrphanedThumbnails { get; set; }
        public long OrphanedPreviews { get; set; }
        public long OrphanedBytes { get; set; }
        public long SkippedFiles { get; set; }

        public long DeletedThumbnails { get; set; }
        public long DeletedPreviews { get; set; }
        public long FreedBytes { get; set; }
        public long FailedFiles { get; set; }

        public long OrphanedFiles => OrphanedThumbnails + OrphanedPreviews;
        public long DeletedFiles => DeletedThumbnails + DeletedPreviews;
    }
}