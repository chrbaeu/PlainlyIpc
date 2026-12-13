namespace PlainlyIpcTests.Internal;

internal sealed class StreamExtensionsTests
{
    private sealed class DelayedFlushStream : MemoryStream
    {
        public TaskCompletionSource FlushGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task FlushAsync(CancellationToken cancellationToken) => FlushGate.Task.WaitAsync(cancellationToken);
    }

    [Test]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2025", Justification = "This test deliberately disposes the lock with active and queued writes.")]
    public async Task DisposeRejectsQueuedAndNewWritesWhileActiveWriteFinishes()
    {
        using var stream = new DelayedFlushStream();
        using var sendLock = new AsyncLock();
        var first = stream.WriteFrameAsync([1], sendLock, CancellationToken.None);
        var second = stream.WriteFrameAsync([2], sendLock, CancellationToken.None);
        sendLock.Dispose();
        await Assert.That(() => second.WaitAsync(TimeSpan.FromSeconds(5))).Throws<ObjectDisposedException>();
        await Assert.That(() => stream.WriteFrameAsync([3], sendLock, CancellationToken.None)).Throws<ObjectDisposedException>();
        stream.FlushGate.SetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        using var reader = new BinaryReader(new MemoryStream(stream.ToArray()));
        await Assert.That(reader.ReadInt32()).IsEqualTo(1);
        await Assert.That(reader.ReadByte()).IsEqualTo((byte)1);
        await Assert.That(stream.Length).IsEqualTo(5L);
    }
}
