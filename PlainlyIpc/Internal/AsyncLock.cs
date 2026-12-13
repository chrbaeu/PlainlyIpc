using System.Threading;

namespace PlainlyIpc.Internal;

internal sealed class AsyncLock : IDisposable
{
    private readonly object syncRoot = new();
    private readonly SemaphoreSlim semaphore = new(1, 1);
    private readonly CancellationTokenSource shutdown = new();
    // One reference for each waiter or holder, plus one until shutdown.Cancel() returns.
    private int references = 1;
    private bool isDisposed;

    public async Task<IDisposable> GetLockAsync(CancellationToken cancellationToken = default)
    {
        lock (syncRoot)
        {
            if (isDisposed) { throw new ObjectDisposedException(nameof(AsyncLock)); }
            references++;
        }

        try
        {
            using var linked = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, shutdown.Token)
                : null;
            await semaphore.WaitAsync(linked?.Token ?? shutdown.Token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            bool cancelledByDispose = e is OperationCanceledException && shutdown.IsCancellationRequested;
            ReleaseReference();
            if (cancelledByDispose) { throw new ObjectDisposedException(nameof(AsyncLock)); }
            throw;
        }

        lock (syncRoot)
        {
            if (!isDisposed) { return new DisposableLock(this); }
        }

        Release();
        throw new ObjectDisposedException(nameof(AsyncLock));
    }

    private void Release()
    {
        semaphore.Release();
        ReleaseReference();
    }

    private void ReleaseReference()
    {
        lock (syncRoot)
        {
            if (--references != 0) { return; }
            semaphore.Dispose();
            shutdown.Dispose();
        }
    }

    public void Dispose()
    {
        lock (syncRoot)
        {
            if (isDisposed) { return; }
            isDisposed = true;
        }
        try
        {
            shutdown.Cancel();
        }
        finally
        {
            ReleaseReference();
        }
    }

    private sealed class DisposableLock(AsyncLock owner) : IDisposable
    {
        private bool isDisposed;

        public void Dispose()
        {
            if (!Interlocked.Exchange(ref isDisposed, true)) { owner.Release(); }
        }
    }
}
