using System.Drawing;

namespace PlainlyIpc.Tests.Ipc;

[Arguments(Transport.Tcp)]
[Arguments(Transport.NamedPipe)]
internal sealed class IpcHandlerTests(Transport transport)
{
    private readonly TestEndpoint endpoint = new(transport);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static TaskCompletionSource<object?> CaptureMessage(IIpcHandler handler)
    {
        TaskCompletionSource<object?> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.MessageReceived += (_, e) => received.TrySetResult(e.Value);
        handler.ErrorOccurred += (_, e) => received.TrySetException(new InvalidOperationException(e.Message));
        return received;
    }

    [Test]
    public async Task ClientSendsStringToServer()
    {
        using var server = await endpoint.CreateServer();
        using var client = await endpoint.CreateClient();
        var received = CaptureMessage(server);

        await client.SendStringAsync(TestData.Text);
        await Assert.That(await received.Task.WaitAsync(Timeout)).IsEqualTo(TestData.Text);
    }

    [Test]
    public async Task ServerRepliesToClient()
    {
        using var server = await endpoint.CreateServer();
        using var client = await endpoint.CreateClient();
        TaskCompletionSource<Task> replySent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.MessageReceived += (_, e) => replySent.TrySetResult(server.SendStringAsync(TestData.Text + e.Value));
        server.ErrorOccurred += (_, e) => replySent.TrySetException(new InvalidOperationException(e.Message));
        var reply = CaptureMessage(client);

        await client.SendStringAsync(TestData.Text);
        await replySent.Task.Unwrap().WaitAsync(Timeout);
        await Assert.That(await reply.Task.WaitAsync(Timeout)).IsEqualTo(TestData.Text + TestData.Text);
    }

    [Test]
    public async Task ReconnectDeliversBothMessages()
    {
        using var server = await endpoint.CreateServer();
        using SemaphoreSlim received = new(0);
        List<string?> messages = [];
        server.MessageReceived += (_, e) =>
        {
            messages.Add(e.Value?.ToString());
            received.Release();
        };

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            var client = await endpoint.CreateClient();
            using (client)
            {
                await Assert.That(await RetryHelper.WaitUntilWithTimeoutAsync(() => server.IsConnected)).IsTrue();
                await Assert.That(await RetryHelper.WaitUntilWithTimeoutAsync(() => client.IsConnected)).IsTrue();
                await client.SendStringAsync(TestData.Text);
            }

            await Assert.That(await received.WaitAsync(Timeout)).IsTrue();
            await Assert.That(messages.Count).IsEqualTo(attempt);
            await Assert.That(messages[^1]).IsEqualTo(TestData.Text);
            await Assert.That(await RetryHelper.WaitUntilWithTimeoutAsync(() => server.IsConnected, false)).IsFalse();
            await Assert.That(client.IsConnected).IsFalse();
        }
    }

    [Test]
    public async Task ClientSendsObject()
    {
        using var server = await endpoint.CreateServer();
        using var client = await endpoint.CreateClient();
        var received = CaptureMessage(server);
        var rectangle = new Rectangle(10, 20, 300, 400);

        await client.SendObjectAsync(rectangle);
        await Assert.That(await received.Task.WaitAsync(Timeout)).IsEqualTo(rectangle);
    }

    [Test]
    public async Task ClientSendsArray()
    {
        using var server = await endpoint.CreateServer();
        using var client = await endpoint.CreateClient();
        var received = CaptureMessage(server);
        string[] data = ["1", "2", "3"];

        await client.SendObjectAsync(data);
        await Assert.That((string[]?)await received.Task.WaitAsync(Timeout)).IsEquivalentTo(data);
    }

    [Test]
    public async Task SendingWithoutClientThrows()
    {
        using var server = await endpoint.CreateServer();
        await Assert.That(() => server.SendStringAsync(TestData.Text)).Throws<IpcException>();
    }
}
