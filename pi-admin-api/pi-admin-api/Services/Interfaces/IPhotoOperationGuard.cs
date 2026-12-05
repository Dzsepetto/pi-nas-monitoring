namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoOperationGuard
    {
        IDisposable? TryAcquire(string operation);
        string? GetCurrentOperation();
        bool IsBusy();
    }
}
