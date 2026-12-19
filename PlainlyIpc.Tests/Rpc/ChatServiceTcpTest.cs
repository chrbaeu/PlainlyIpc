using PlainlyIpc.Tests.Rpc.Services;
using System.Net;

namespace PlainlyIpc.Tests.Rpc;

internal sealed class ChatServiceTcpTest
{
    private readonly IPEndPoint ipEndPoint = ConnectionAddressFactory.GetIpEndPoint();
    private readonly TaskCompletionSource<string> tsc = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Test]
    public async Task ChatTest()
    {
        IpcFactory ipcFactory = new();
        TaskCompletionSource serverRelayTsc = new(TaskCreationOptions.RunContinuationsAsynchronously);

        using IIpcHandler server = await ipcFactory.CreateTcpIpcServer(ipEndPoint);
        using IIpcHandler client = await ipcFactory.CreateTcpIpcClient(ipEndPoint);

        server.RegisterService<IChatService>(new ChatService(msg =>
        {
            var relayTask = server.ExecuteRemote<IChatService>(x => x.SendMessage(msg));
            _ = relayTask.ContinueWith(completedTask =>
            {
                if (completedTask.IsFaulted)
                {
                    serverRelayTsc.TrySetException(completedTask.Exception!.InnerExceptions);
                    return;
                }

                if (completedTask.IsCanceled)
                {
                    serverRelayTsc.TrySetCanceled();
                    return;
                }

                serverRelayTsc.TrySetResult();
            }, TaskScheduler.Default);
        }));

        client.RegisterService<IChatService>(new ChatService(tsc.SetResult));

        await client.ExecuteRemote<IChatService>(x => x.SendMessage(TestData.Text));

        var result = await tsc.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await serverRelayTsc.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(result).IsEqualTo(TestData.Text);
    }
}

