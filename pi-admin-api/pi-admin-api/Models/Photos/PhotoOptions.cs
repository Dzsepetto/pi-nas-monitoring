namespace pi_admin_api.Models.Photos
{
    public class PhotoOptions
    {
        public string RootPath { get; set; } = string.Empty;

        public string DatabasePath { get; set; } = string.Empty;

        public string CachePath { get; set; } = string.Empty;

        public int ThumbnailSize { get; set; } = 256;

        public int ThumbnailQuality { get; set; } = 80;

        public int PreviewMaxSize { get; set; } = 2048;

        public int PreviewQuality { get; set; } = 85;

        public long PreviewCacheMaxBytes { get; set; } = 100_000_000_000L;

        public long MinimumFreeSpaceBytes { get; set; } = 50_000_000_000L;

        public int MaxParallelProcessing { get; set; } = 2;
    }
}