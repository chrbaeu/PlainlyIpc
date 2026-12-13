namespace PlainlyIpcTests.Internal;

internal sealed class FrameReceiverTests
{
    [Test]
    public async Task ReceiveContinuesWhileHandlerBlocksAndDrainsBeforeDisconnect()
    {
        using MemoryStream stream = new([.. BitConverter.GetBytes(1), 41, .. BitConverter.GetBytes(1), 42]);
        using ManualResetEventSlim endOfStream = new();
        List<int> events = [];

        await FrameReceiver.ReceiveAsync(stream, e =>
        {
            if (e.Data[0] == 41 && !endOfStream.Wait(TimeSpan.FromSeconds(5)))
            {
                throw new TimeoutException("The first handler blocked the receive loop.");
            }
            events.Add(e.Data[0]);
        }, e => events.Add((int)e.ErrorCode), endOfStream.Set, CancellationToken.None);

        await Assert.That(events.SequenceEqual([41, 42, (int)ErrorEventCode.ConnectionLost])).IsTrue();
    }
}
