using System.IO.Pipes;

namespace PlainlyIpc.Tests.Internal;

internal sealed class FrameReceiverTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ClosingPipeDuringReadReportsLossUnlessLocallyCancelled(bool cancel)
    {
        var name = ConnectionAddressFactory.GetNamedPipeName();
        using NamedPipeServerStream server = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using NamedPipeClientStream client = new(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(server.WaitForConnectionAsync(), client.ConnectAsync(5000));
        using CancellationTokenSource cancellation = new();
        List<ErrorEventCode> errors = [];
#pragma warning disable CA2025 // The test intentionally closes the pipe during a pending read.
        var receiving = FrameReceiver.ReceiveAsync(server, _ => { }, e => errors.Add(e.ErrorCode), () => { }, cancellation.Token);
#pragma warning restore CA2025

        if (cancel) { await cancellation.CancelAsync(); }
        await server.DisposeAsync();
        await receiving.WaitAsync(TimeSpan.FromSeconds(5));

        if (cancel) { await Assert.That(errors).IsEmpty(); }
        else { await Assert.That(errors.SequenceEqual([ErrorEventCode.ConnectionLost])).IsTrue(); }
    }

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
