using PlainlyIpc.Tests.Rpc.Services;

namespace PlainlyIpc.Tests.Rpc;

internal sealed class ChatServiceTests
{
    [Test]
    [Arguments(Transport.Tcp)]
    [Arguments(Transport.NamedPipe)]
    public async Task ServerRelaysMessageToClient(Transport transport)
    {
        var endpoint = new TestEndpoint(transport);
        using var server = await endpoint.CreateServer();
        using var client = await endpoint.CreateClient();
        TaskCompletionSource<Task> relay = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<string> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.ErrorOccurred += (_, e) => relay.TrySetException(new InvalidOperationException(e.Message));
        server.RegisterService<IChatService>(new ChatService(message =>
            relay.SetResult(server.ExecuteRemote<IChatService>(service => service.SendMessage(message)))));
        client.RegisterService<IChatService>(new ChatService(received.SetResult));

        await client.ExecuteRemote<IChatService>(service => service.SendMessage(TestData.Text));
        await relay.Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(await received.Task.WaitAsync(TimeSpan.FromSeconds(5))).IsEqualTo(TestData.Text);
    }
}
