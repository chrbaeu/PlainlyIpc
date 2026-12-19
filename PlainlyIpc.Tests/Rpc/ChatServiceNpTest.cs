using PlainlyIpc.Tests.Rpc.Services;

namespace PlainlyIpc.Tests.Rpc;

internal sealed class ChatServiceNpTest
{
    private readonly string namedPipeName = ConnectionAddressFactory.GetNamedPipeName();
    private readonly IpcFactory ipcFactory = new();

    [Test]
    public async Task SendMessageTest()
    {
        TaskCompletionSource<string> tsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IIpcHandler handlerS = await ipcFactory.CreateNamedPipeIpcServer(namedPipeName);
        handlerS.ErrorOccurred += (sender, e) =>
        {
            tsc.TrySetException(new InvalidOperationException(e.Message));
        };
        handlerS.RegisterService<IChatService>(new ChatService(x =>
        {
            tsc.TrySetResult(x);
        }));

        using IIpcHandler handlerC = await ipcFactory.CreateNamedPipeIpcClient(namedPipeName);
        await handlerC.ExecuteRemote<IChatService>(x => x.SendMessage(TestData.Text));

        var result = await tsc.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(result).IsEqualTo(TestData.Text);
    }
}
