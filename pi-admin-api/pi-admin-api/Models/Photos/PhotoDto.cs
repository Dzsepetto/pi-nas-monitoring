namespace pi_admin_api.Models.Photos
{
    public class PhotoDto
    {
        public string Id { get; set; } = string.Empty;

        public string FileName { get; set; } = string.Empty;

        public string RelativePath { get; set; } = string.Empty;

        public string ContentType { get; set; } = string.Empty;

        public long SizeBytes { get; set; }

        public DateTime TakenAt { get; set; }

        public string ThumbnailUrl { get; set; } = string.Empty;
        public string PreviewUrl { get; set; } = string.Empty;
        public string OriginalUrl { get; set; } = string.Empty;

        public string DownloadUrl { get; set; } = string.Empty;
    }
}