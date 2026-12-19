namespace PlainlyIpc.Tests.Internal;

internal sealed class AsyncLockTests
{
    [Test]
    public async Task ConcurrentDisposeRejectsWaiterWhileLockIsHeld()
    {
        using AsyncLock gate = new();
        using var holder = await gate.GetLockAsync();
        var waiting = gate.GetLockAsync();
        await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(gate.Dispose)));
        await Assert.That(async () =>
        {
            using var unexpected = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        }).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task CancelledWaitAndRepeatedReleasePreserveExclusiveAccess()
    {
        using AsyncLock gate = new();
        using var first = await gate.GetLockAsync();
        using CancellationTokenSource cancellation = new();
        var cancelled = gate.GetLockAsync(cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.That(async () => { using var unexpected = await cancelled; }).Throws<OperationCanceledException>();

        first.Dispose();
        using var second = await gate.GetLockAsync().WaitAsync(TimeSpan.FromSeconds(5));
        first.Dispose();
        var waiting = gate.GetLockAsync();
        await Assert.That(waiting.IsCompleted).IsFalse();
        second.Dispose();
        using var third = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
