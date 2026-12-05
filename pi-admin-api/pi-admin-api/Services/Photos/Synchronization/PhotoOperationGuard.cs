using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoOperationGuard : IPhotoOperationGuard
    {
        private readonly object _lock = new();

        private OperationLease? _activeLease;
        private string? _currentOperation;

        public IDisposable? TryAcquire(string operation)
        {
            if (string.IsNullOrWhiteSpace(operation))
                throw new ArgumentException("Operation name is required.", nameof(operation));

            lock (_lock)
            {
                if (_activeLease != null)
                    return null;

                var lease = new OperationLease(this);

                _activeLease = lease;
                _currentOperation = operation;

                return lease;
            }
        }

        public string? GetCurrentOperation()
        {
            lock (_lock)
            {
                return _currentOperation;
            }
        }

        public bool IsBusy()
        {
            lock (_lock)
            {
                return _activeLease != null;
            }
        }

        private void Release(OperationLease lease)
        {
            lock (_lock)
            {
                if (!ReferenceEquals(_activeLease, lease))
                    return;

                _activeLease = null;
                _currentOperation = null;
            }
        }

        private sealed class OperationLease : IDisposable
        {
            private PhotoOperationGuard? _owner;

            public OperationLease(PhotoOperationGuard owner)
            {
                _owner = owner;
            }

            public void Dispose()
            {
                var owner = Interlocked.Exchange(ref _owner, null);

                owner?.Release(this);
            }
        }
    }
}