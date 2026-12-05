namespace pi_admin_api.Models.Storage
{
    public class StorageGuardResult
    {
        public bool IsAvailable { get; set; }
        public string StorageUuid { get; set; } = string.Empty;
        public string? Device { get; set; }
        public string? MountPath { get; set; }
        public string? ResolvedPath { get; set; }
        public string? ErrorMessage { get; set; }
    }
}