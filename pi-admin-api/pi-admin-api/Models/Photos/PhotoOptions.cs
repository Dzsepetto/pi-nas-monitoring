namespace pi_admin_api.Models.Photos
{
    public class PhotoOptions
    {
        public string RootPath { get; set; } = string.Empty;

        public string DatabasePath { get; set; } = string.Empty;

        public int ThumbnailSize { get; set; } = 256;

        public int ThumbnailQuality { get; set; } = 80;

        public int PreviewMaxSize { get; set; } = 2048;

        public int PreviewQuality { get; set; } = 85;

        public int MaxParallelProcessing { get; set; } = 2;
    }
}