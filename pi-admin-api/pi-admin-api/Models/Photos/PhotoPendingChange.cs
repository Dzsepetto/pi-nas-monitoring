namespace pi_admin_api.Models.Photos
{
    public class PhotoPendingChange
    {
        public string RelativePath { get; set; } = string.Empty;
        public PhotoChangeType ChangeType { get; set; }
        public DateTime DetectedAt { get; set; }
        public string Version { get; set; } = string.Empty;
    }
}