namespace PlainlyIpc.Tests.Internal;

internal sealed class StreamExtensionsTests
{
    [Test]
    public async Task ReadFrameAsyncPreservesFrameBoundaries()
    {
        using MemoryStream stream = new([.. BitConverter.GetBytes(0), .. BitConverter.GetBytes(2), 1, 2]);
        byte[] lengthBuffer = new byte[sizeof(int)];

        var empty = await stream.ReadFrameAsync(lengthBuffer, CancellationToken.None);
        var data = await stream.ReadFrameAsync(lengthBuffer, CancellationToken.None);

        await Assert.That(empty).IsEmpty();
        await Assert.That(data.SequenceEqual(new byte[] { 1, 2 })).IsTrue();
    }

    [Test]
    public async Task ReadFrameAsyncRejectsIncompletePayload()
    {
        using MemoryStream stream = new([.. BitConverter.GetBytes(2), 1]);
        await Assert.That(() => stream.ReadFrameAsync(new byte[sizeof(int)], CancellationToken.None))
            .Throws<EndOfStreamException>();
    }

    [Test]
    public async Task ReadFrameAsyncRejectsNegativeLength()
    {
        using MemoryStream stream = new(BitConverter.GetBytes(-1));
        await Assert.That(() => stream.ReadFrameAsync(new byte[sizeof(int)], CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    private sealed class DelayedFlushStream : MemoryStream
    {
        public TaskCompletionSource FlushGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task FlushAsync(CancellationToken cancellationToken) => FlushGate.Task.WaitAsync(cancellationToken);
    }

    [Test]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2025", Justification = "Both writes are awaited through exception assertions.")]
    public async Task FailedFlushClosesStreamBeforeQueuedWrite()
    {
        using var stream = new DelayedFlushStream();
        using var sendLock = new AsyncLock();
        var first = stream.WriteFrameAsync([1], sendLock, CancellationToken.None);
        var second = stream.WriteFrameAsync([2], sendLock, CancellationToken.None);

        stream.FlushGate.SetException(new IOException("Flush failed."));

        await Assert.That(() => first.WaitAsync(TimeSpan.FromSeconds(5))).Throws<IOException>();
        await Assert.That(() => second.WaitAsync(TimeSpan.FromSeconds(5))).Throws<ObjectDisposedException>();
        await Assert.That(stream.ToArray().Length).IsEqualTo(sizeof(int) + 1);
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
