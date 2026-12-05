using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoCacheGuard : IPhotoCacheGuard
    {
        private readonly SemaphoreSlim _semaphore = new(1, 1);

        public async Task<IDisposable> AcquireAsync(CancellationToken cancellationToken = default)
        {
            await _semaphore.WaitAsync(cancellationToken);

            return new CacheLease(_semaphore);
        }

        public IDisposable? TryAcquire()
        {
            if (!_semaphore.Wait(0))
                return null;

            return new CacheLease(_semaphore);
        }

        public bool IsBusy()
        {
            return _semaphore.CurrentCount == 0;
        }

        private sealed class CacheLease : IDisposable
        {
            private SemaphoreSlim? _semaphore;

            public CacheLease(SemaphoreSlim semaphore)
            {
                _semaphore = semaphore;
            }

            public void Dispose()
            {
                var semaphore = Interlocked.Exchange(ref _semaphore, null);

                semaphore?.Release();
            }
        }
    }
}