namespace pi_admin_api.Models.Photos
{
    public class PhotoEntity
    {
        public string Id { get; set; } = string.Empty;

        public string FileName { get; set; } = string.Empty;

        public string RelativePath { get; set; } = string.Empty;

        public string ContentType { get; set; } = string.Empty;

        public long SizeBytes { get; set; }

        public int? Width { get; set; }

        public int? Height { get; set; }

        public DateTime TakenAt { get; set; }

        public DateTime LastModified { get; set; }

        public DateTime IndexedAt { get; set; }

        public string? ThumbnailPath { get; set; }

        public string? PreviewPath { get; set; }
        public long? PreviewSizeBytes { get; set; }

        public DateTime? PreviewLastAccessedAt { get; set; }
    }
}