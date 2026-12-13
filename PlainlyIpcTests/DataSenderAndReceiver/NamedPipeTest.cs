using PlainlyIpc.NamedPipe;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace PlainlyIpcTests.NamedPipe;

public class NamedPipeTest
{
    private readonly string namedPipeName = ConnectionAddressFactory.GetNamedPipeName();

    [Test]
    public async Task SendAndReceiveData()
    {
        TaskCompletionSource<byte[]> tsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using NamedPipeServer server = new(namedPipeName);
        server.DataReceived += (object? sender, DataReceivedEventArgs e) =>
        {
            tsc.SetResult(e.Data);
        };
        var serverTask = Task.Run(() => server.StartAsync());

        using NamedPipeClient client = new(namedPipeName);
        await client.ConnectAsync();

        await client.SendAsync(Encoding.UTF8.GetBytes(TestData.Text));

        var data = await tsc.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.That(data).IsEquivalentTo(Encoding.UTF8.GetBytes(TestData.Text));
    }

    [Test]
    public async Task ReconnectPreservesPipeSecurity()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        using var identity = WindowsIdentity.GetCurrent();
        PipeSecurity security = new();
        security.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        using NamedPipeServer server = new(namedPipeName, security);
        _ = server.StartAsync();
        for (int i = 0; i < 2; i++)
        {
            using NamedPipeClientStream client = new(".", namedPipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(5000);
            await Assert.That(await RetryHelper.WaitUntilWithTimeoutAsync(() => server.IsConnected)).IsTrue();
            var actual = client.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
            await Assert.That(actual).IsEqualTo(security.GetSecurityDescriptorSddlForm(AccessControlSections.Access));
        }
    }

    [Test]
    public async Task ConcurrentWritesPreserveFrames()
    {
        using NamedPipeServer server = new(namedPipeName);
        using NamedPipeClient client = new(namedPipeName);
        const int count = 16;
        var received = Enumerable.Range(0, count)
            .Select(_ => new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        server.DataReceived += (_, e) => received[e.Data[0]].TrySetResult(e.Data);
        _ = server.StartAsync();
        await client.ConnectAsync();
        var frames = Enumerable.Range(0, count).Select(i => Enumerable.Repeat((byte)i, 65536 + i).ToArray()).ToArray();
        await Task.WhenAll(frames.Select(client.SendAsync)).WaitAsync(TimeSpan.FromSeconds(5));
        var results = await Task.WhenAll(received.Select(r => r.Task)).WaitAsync(TimeSpan.FromSeconds(5));
        for (int i = 0; i < count; i++)
        {
            await Assert.That(results[i].SequenceEqual(frames[i])).IsTrue();
        }
    }

    [Test]
    public async Task NamedPipeInUseTest()
    {
        using NamedPipeServer server1 = new(namedPipeName);

        await Assert.That(async () =>
        {
            using NamedPipeServer server2 = new(namedPipeName);
            await Task.CompletedTask;
        }).Throws<IOException>();
    }

    [Test]
    public async Task ConnectAndReconnectTest()
    {
        TaskCompletionSource<ErrorOccurredEventArgs> errorTsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<string> resultTsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using NamedPipeServer server = new(namedPipeName);
        server.DataReceived += (object? sender, DataReceivedEventArgs e) =>
        {
            resultTsc.SetResult(Encoding.UTF8.GetString(e.Data));
        };
        server.ErrorOccurred += (object? sender, ErrorOccurredEventArgs e) =>
        {
            errorTsc.TrySetResult(e);
        };
        var serverTask = Task.Run(() => server.StartAsync());

        NamedPipeClient client = new(namedPipeName);
        await client.ConnectAsync();
        await Task.Delay(100);
        client.Dispose();

        var erros = await errorTsc.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.That(erros.ErrorCode).IsEqualTo(ErrorEventCode.ConnectionLost);

        client = new(namedPipeName);
        await client.ConnectAsync();
        await client.SendAsync(Encoding.UTF8.GetBytes(TestData.Text));
        client.Dispose();

        var result = await resultTsc.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.That(result).IsEqualTo(TestData.Text);
    }

    [Test]
    public async Task ServerFailedTest()
    {
        NamedPipeServer server = new(namedPipeName);

        using NamedPipeClient client = new(namedPipeName);
        await client.ConnectAsync();

        server.Dispose();

        await RetryHelper.WaitUntilWithTimeoutAsync(() => client.IsConnected, false);

        await Assert.That(async () =>
        {
            await client.SendAsync(Encoding.UTF8.GetBytes(TestData.Text));
        }).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task NoServerTest()
    {
        using NamedPipeClient client = new(namedPipeName);

        await Assert.That(async () =>
        {
            await client.ConnectAsync(250);
        }).Throws<TimeoutException>();
    }
}
