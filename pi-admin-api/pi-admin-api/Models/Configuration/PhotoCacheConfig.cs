namespace pi_admin_api.Models.Configuration
{
    public class PhotoCacheConfig
    {
        public string StorageUuid { get; set; } = string.Empty;
        public string RelativePath { get; set; } = string.Empty;
        public long PreviewCacheMaxBytes { get; set; }
        public long MinimumFreeSpaceBytes { get; set; }
        public long EvictionBufferBytes { get; set; }
        public int EvictionBatchSize { get; set; }
    }
}
