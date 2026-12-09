namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoCacheStorageGuard
    {
        string CacheRoot { get; }

        void ValidateStorage();
        void ValidateDirectory(string path);
        void ValidateFile(string path);
        long GetAvailableFreeSpace();
    }
}