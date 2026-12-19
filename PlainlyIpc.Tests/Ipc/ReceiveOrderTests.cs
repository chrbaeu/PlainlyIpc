namespace PlainlyIpc.Tests.Ipc;

internal sealed class ReceiveOrderTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AllFramesArriveInOrderBeforeDisconnectDespiteHandlerFailure(bool useTcp)
    {
        IpcFactory factory = new();
        var endpoint = ConnectionAddressFactory.GetIpEndPoint();
        var pipe = ConnectionAddressFactory.GetNamedPipeName();
        using var receiver = useTcp
            ? await factory.CreateTcpIpcReceiver(endpoint)
            : await factory.CreateNamedPipeIpcReceiver(pipe);

        const int count = 1000;
        List<int> received = [];
        List<ErrorEventCode> errors = [];
        TaskCompletionSource disconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        receiver.MessageReceived += (_, e) =>
        {
            int value = BitConverter.ToInt32(((Memory<byte>)e.Value!).Span);
            received.Add(value);
            if (value == 1) { throw new InvalidOperationException("Handler failed."); }
        };
        receiver.ErrorOccurred += (_, e) =>
        {
            errors.Add(e.ErrorCode);
            if (e.ErrorCode == ErrorEventCode.ConnectionLost) { disconnected.TrySetResult(); }
        };

        using (var sender = useTcp
            ? await factory.CreateTcpIpcSender(endpoint)
            : await factory.CreateNamedPipeIpcSender(pipe))
        {
            for (int i = 0; i < count; i++)
            {
                await sender.SendAsync(BitConverter.GetBytes(i));
            }
        }

        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.That(received.SequenceEqual(Enumerable.Range(0, count))).IsTrue();
        await Assert.That(errors.SequenceEqual([ErrorEventCode.EventHandlerError, ErrorEventCode.ConnectionLost])).IsTrue();
    }
}
