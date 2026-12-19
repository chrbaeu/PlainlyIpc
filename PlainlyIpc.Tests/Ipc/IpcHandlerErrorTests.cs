using PlainlyIpc.Rpc;
using PlainlyIpc.Tests.Rpc.Services;

namespace PlainlyIpc.Tests.Ipc;

internal sealed class IpcHandlerErrorTests
{
    [Test]
    public async Task SenderDisposalRejectsWaitersWithoutMaskingActiveSendFailure()
    {
        using TestTransport transport = new();
        using IpcSender sender = new(transport, new JsonObjectConverter());
        var active = sender.SendStringAsync("first");
        var waiting = sender.SendAsync(new byte[] { 1 });
        var queued = sender.SendMessageAsync(IpcMessageType.RemoteMessage, new byte[] { 2 });
        sender.Dispose();

        await Assert.That(() => waiting.WaitAsync(TimeSpan.FromSeconds(5))).Throws<ObjectDisposedException>();
        await Assert.That(() => queued.WaitAsync(TimeSpan.FromSeconds(5))).Throws<ObjectDisposedException>();
        transport.SendCompletion.SetException(new IOException("Connection lost."));
        await Assert.That(() => active).Throws<IpcException>();
    }

    [Test]
    public async Task FailedTargetDoesNotFallBackToDefaultSender()
    {
        using TestTransport transport = new();
        using TestTransport target = new();
        using IIpcMessageSender sender = new IpcSender(transport, new JsonObjectConverter());
        transport.SendCompletion.SetResult();
        target.Disconnect();
        target.SendCompletion.SetException(new IOException("Connection lost."));

        await Assert.That(() => sender.SendMessageAsync(IpcMessageType.RemoteMessage, new byte[] { 1 }, target))
            .Throws<IpcException>();
        await Assert.That(transport.SendCount).IsEqualTo(0);
    }

    [Test]
    public async Task MalformedRpcMessageDoesNotInterruptReception()
    {
        using TestTransport transport = new();
        using IpcHandler handler = new(transport, new JsonObjectConverter());
        List<ErrorOccurredEventArgs> errors = [];
        bool received = false;
        handler.ErrorOccurred += (_, e) => errors.Add(e);
        handler.MessageReceived += (_, _) => received = true;

        transport.Receive([(byte)IpcMessageType.RemoteMessage, 0]);
        transport.Receive([(byte)IpcMessageType.RawData, 42]);

        await Assert.That(errors.Single().ErrorCode).IsEqualTo(ErrorEventCode.DataProcessingError);
        await Assert.That(received).IsTrue();
    }

    [Test]
    public async Task MessageReceivedExceptionIsReported()
    {
        using TestTransport transport = new();
        using IpcHandler handler = new(transport, new JsonObjectConverter());
        var exception = new InvalidOperationException();
        List<ErrorOccurredEventArgs> errors = [];
        handler.MessageReceived += (_, _) => throw exception;
        handler.ErrorOccurred += (_, _) => throw new InvalidOperationException();
        handler.ErrorOccurred += (_, e) => errors.Add(e);

        transport.Receive([(byte)IpcMessageType.RawData, 42]);

        var error = errors.Single();
        await Assert.That(error.ErrorCode).IsEqualTo(ErrorEventCode.EventHandlerError);
        await Assert.That(error.Exception).IsEqualTo(exception);
    }

    [Test]
    public async Task ThrowingErrorSubscriberDoesNotBlockOtherSubscribers()
    {
        using TestTransport transport = new();
        using IpcHandler handler = new(transport, new JsonObjectConverter());
        bool secondHandlerCalled = false;
        handler.ErrorOccurred += (_, _) => throw new InvalidOperationException();
        handler.ErrorOccurred += (_, _) => secondHandlerCalled = true;

        transport.Disconnect();
        await Assert.That(secondHandlerCalled).IsTrue();
    }

    [Test]
    public async Task ReceiverRejectsUnknownTypesAndUnterminatedStringsAndContinues()
    {
        using TestTransport transport = new();
        using IpcReceiver receiver = new(transport, new JsonObjectConverter());
        List<ErrorEventCode> errors = [];
        List<object?> messages = [];
        receiver.ErrorOccurred += (_, _) => throw new InvalidOperationException();
        receiver.ErrorOccurred += (_, e) => errors.Add(e.ErrorCode);
        receiver.MessageReceived += (_, e) => messages.Add(e.Value);

        transport.Receive([255, 0]);
        transport.Receive([(byte)IpcMessageType.StringData, 65]);
        transport.Receive([(byte)IpcMessageType.StringData, 0]);

        await Assert.That(errors.SequenceEqual([ErrorEventCode.DataProcessingError, ErrorEventCode.DataProcessingError])).IsTrue();
        await Assert.That(messages.Single()).IsEqualTo(string.Empty);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RpcReplyUsesExplicitTargetOrConfiguredSender(bool hasReplySender)
    {
        using TestTransport sender = new();
        using TestTransport receiver = new();
        using TestTransport target = new();
        using IpcHandler handler = new(sender, receiver, new JsonObjectConverter());
        handler.RegisterService<IRpcTestService>(new RpcTestService());
        var call = new RemoteCall(Guid.NewGuid(), typeof(IRpcTestService), nameof(IRpcTestService.GetTask), [], []);
        byte[] data = [(byte)IpcMessageType.RemoteMessage, .. call.AsBytes()];
        sender.SendCompletion.SetResult();
        target.SendCompletion.SetResult();

        if (hasReplySender) { receiver.Receive(data, target); }
        else { receiver.Receive(data); }

        await (hasReplySender ? target : sender).SendStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(sender.SendCount).IsEqualTo(hasReplySender ? 0 : 1);
        await Assert.That(target.SendCount).IsEqualTo(hasReplySender ? 1 : 0);
        await Assert.That(receiver.SendCount).IsEqualTo(0);
    }

    [Test]
    public async Task FailedAsyncResponseIsReported()
    {
        using TestTransport transport = new();
        using IpcHandler handler = new(transport, new JsonObjectConverter());
        handler.RegisterService<IRpcTestService>(new RpcTestService());
        TaskCompletionSource<ErrorOccurredEventArgs> error = new(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.ErrorOccurred += (_, e) => error.TrySetResult(e);
        var call = new RemoteCall(Guid.NewGuid(), typeof(IRpcTestService), nameof(IRpcTestService.GetTask), [], []);

        transport.Receive([(byte)IpcMessageType.RemoteMessage, .. call.AsBytes()]);
        var exception = new IOException("Connection lost.");
        transport.SendCompletion.SetException(exception);

        var result = await error.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(result.ErrorCode).IsEqualTo(ErrorEventCode.DataProcessingError);
        await Assert.That(result.Exception?.InnerException).IsEqualTo(exception);
    }

    [Test]
    [Arguments(-1, 0)]
    [Arguments(2, 1)]
    [Arguments(65536, 65536)]
    public async Task RejectsInvalidGenericArgumentCount(int count, int remainingBytes)
    {
        var call = new RemoteCall(Guid.NewGuid(), typeof(IRpcTestService), nameof(IRpcTestService.GetTask), [], []);
        var bytes = call.AsBytes();
        // With no generic arguments the count is the last field.
        BitConverter.GetBytes(count).CopyTo(bytes, bytes.Length - sizeof(int));
        Array.Resize(ref bytes, bytes.Length + remainingBytes);
        BitConverter.GetBytes(bytes.LongLength).CopyTo(bytes, 0);

        await Assert.That(() => { RemoteMessageHelper.FromBytes(bytes); }).Throws<InvalidDataException>();
    }

    [Test]
    public async Task RejectsMethodsOutsideRegisteredInterface()
    {
        var call = new RemoteCall(Guid.NewGuid(), typeof(IRpcTestService), nameof(object.ToString), [], []);
        var result = await RemoteCallExecutor.Execute(call, new RpcTestService(), new JsonObjectConverter());

        await Assert.That(result.MsgType).IsEqualTo(RemoteMsgType.RemoteError);
        await Assert.That(result.Uuid).IsEqualTo(call.Uuid);
    }

    [Test]
    public async Task InvalidRpcParameterReturnsErrorForOriginalCall()
    {
        var call = new RemoteCall(Guid.NewGuid(), typeof(IRpcTestService), nameof(IRpcTestService.NoResultOp), [[0]], []);

        var result = await RemoteCallExecutor.Execute(call, new RpcTestService(), new JsonObjectConverter());

        await Assert.That(result.MsgType).IsEqualTo(RemoteMsgType.RemoteError);
        await Assert.That(result.Uuid).IsEqualTo(call.Uuid);
    }

    private sealed class TestTransport : IDataHandler
    {
        public event EventHandler<DataReceivedEventArgs>? DataReceived;
        public event EventHandler<ErrorOccurredEventArgs>? ErrorOccurred;
        public bool IsConnected { get; private set; } = true;
        public TaskCompletionSource SendStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SendCompletion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Receive(byte[] data) => DataReceived?.Invoke(this, new(data));
        public void Receive(byte[] data, IDataSender replySender) => DataReceived?.Invoke(this, new(data, replySender));
        public int SendCount { get; private set; }
        public Task SendAsync(byte[] data)
        {
            SendCount++;
            SendStarted.TrySetResult();
            return SendCompletion.Task;
        }

        public void Disconnect()
        {
            IsConnected = false;
            ErrorOccurred?.Invoke(this, new(ErrorEventCode.ConnectionLost, "Connection lost.", null));
        }

        public void Dispose()
        {
            DataReceived = null;
            ErrorOccurred = null;
        }
    }
}
