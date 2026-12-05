namespace pi_admin_api.Models.Photos
{
    public class PhotoSyncState
    {
        public bool RequiresFullScan { get; set; } = true;
        public string? FullScanReason { get; set; }
        public long FullScanVersion { get; set; }
        public DateTime? LastSyncAt { get; set; }
        public DateTime? LastFullScanAt { get; set; }
    }
}