namespace pi_admin_api.Models.Configuration
{
    public class PhotoLibraryConfig
    {
        public bool Enabled { get; set; } = true;
        public string StorageUuid { get; set; } = string.Empty;
        public string RelativePath { get; set; } = string.Empty;
        public bool WatcherEnabled { get; set; } = true;
        public bool GenerateThumbnailsOnSync { get; set; } = true;
        public bool GeneratePreviewsOnSync { get; set; } = true;
    }
}