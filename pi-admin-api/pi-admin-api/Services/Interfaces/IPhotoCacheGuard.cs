namespace pi_admin_api.Services.Interfaces
{
    public interface IPhotoCacheGuard
    {
        Task<IDisposable> AcquireAsync(CancellationToken cancellationToken = default);
        IDisposable? TryAcquire();
        bool IsBusy();
    }
}
