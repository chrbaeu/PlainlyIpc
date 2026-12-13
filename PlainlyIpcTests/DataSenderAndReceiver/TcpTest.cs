using PlainlyIpc.Tcp;
using System.Net;
using System.Net.Sockets;

namespace PlainlyIpcTests.Tcp;

public class TcpTest
{
    private readonly IPEndPoint ipEndPoint = ConnectionAddressFactory.GetIpEndPoint();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task SendFailureReportsConnectionLostOnce(bool startReceiveBeforeSend)
    {
        using TcpListener listener = new(ipEndPoint);
        listener.Start();
        using TcpClient peer = new();
        await peer.ConnectAsync(ipEndPoint);
        using var socket = await listener.AcceptTcpClientAsync();
        using ManagedTcpClient client = new(socket);
        List<ErrorEventCode> errors = [];
        client.ErrorOccurred += (_, e) => errors.Add(e.ErrorCode);
        var receiving = startReceiveBeforeSend ? client.StartReceiveLoopAsync() : null;

        socket.Client.Shutdown(SocketShutdown.Send);
        await Assert.That(() => client.SendAsync([42])).Throws<IOException>();
        receiving ??= client.StartReceiveLoopAsync();
        await receiving.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.That(client.IsConnected).IsFalse();
        await Assert.That(errors.SequenceEqual([ErrorEventCode.ConnectionLost])).IsTrue();
    }

    [Test]
    public async Task DisposeBeforeReceiveLoopStartCompletesWithoutError()
    {
        using TcpListener listener = new(ipEndPoint);
        listener.Start();
        using TcpClient peer = new();
        await peer.ConnectAsync(ipEndPoint);
        using var socket = await listener.AcceptTcpClientAsync();
        using ManagedTcpClient client = new(socket);
        List<ErrorEventCode> errors = [];
        client.ErrorOccurred += (_, e) => errors.Add(e.ErrorCode);

        client.Dispose();
        await client.StartReceiveLoopAsync().WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.That(client.IsConnected).IsFalse();
        await Assert.That(errors).IsEmpty();
    }

    [Test]
    public async Task IncomingHandlerFailureDisposesClientAndKeepsListenerRunning()
    {
        using ManagedTcpListener listener = new(ipEndPoint);
        TaskCompletionSource<ErrorOccurredEventArgs> error = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<ManagedTcpClient> next = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ManagedTcpClient? rejected = null;
        listener.IncomingTcpClient += (_, e) =>
        {
            if (rejected is null)
            {
                rejected = e.TcpClient;
                throw new InvalidOperationException("Rejected connection");
            }
            next.TrySetResult(e.TcpClient);
        };
        listener.ErrorOccurred += (_, _) => throw new InvalidOperationException("Error handler failed.");
        listener.ErrorOccurred += (_, e) => error.TrySetResult(e);
        _ = listener.StartListenAsync();

        using TcpClient first = new();
        await first.ConnectAsync(ipEndPoint);
        var failure = await error.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(failure.ErrorCode).IsEqualTo(ErrorEventCode.EventHandlerError);
        await Assert.That(() => rejected!.SendAsync([1])).Throws<ObjectDisposedException>();

        using TcpClient second = new();
        await second.ConnectAsync(ipEndPoint);
        using var accepted = await next.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(accepted.IsConnected).IsTrue();
    }

    [Test]
    public async Task ServerReceivesFirstFrameImmediatelyAfterConnect()
    {
        using ManagedTcpServer server = new(ipEndPoint);
        TaskCompletionSource<byte[]> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.DataReceived += (_, e) => received.TrySetResult(e.Data);
        _ = server.StartAsync();

        using ManagedTcpClient client = new(ipEndPoint);
        await client.ConnectAsync();
        await client.SendAsync([42]);

        var data = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(data.Single()).IsEqualTo((byte)42);
    }

    [Test]
    public async Task RepeatedReceiveLoopStartIsIgnored()
    {
        using ManagedTcpServer server = new(ipEndPoint);
        _ = server.StartAsync();
        using ManagedTcpClient client = new(ipEndPoint);
        await client.ConnectAsync();

        await client.StartReceiveLoopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(client.IsConnected).IsTrue();
    }

    [Test]
    public async Task AcceptedConnectionUsesPeerEndpoint()
    {
        using ManagedTcpListener listener = new(ipEndPoint);
        TaskCompletionSource<ManagedTcpClient> connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        listener.IncomingTcpClient += (_, e) => connected.TrySetResult(e.TcpClient);
        _ = listener.StartListenAsync();
        using TcpClient peer = new(AddressFamily.InterNetwork);
        await peer.ConnectAsync(ipEndPoint);
        using var accepted = await connected.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(accepted.Endpoint).IsEqualTo((IPEndPoint)peer.Client.LocalEndPoint!);
    }

    [Test]
    public async Task ServerDisposeDisconnectsAllClients()
    {
        using ManagedTcpServer server = new(ipEndPoint);
        var listening = server.StartAsync();
        using ManagedTcpClient first = new(ipEndPoint);
        using ManagedTcpClient second = new(ipEndPoint);
        await ConnectAndVerifyBroadcast(server, [first, second]);

        server.Dispose();
        server.Dispose();
        await listening.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.That(server.IsConnected).IsFalse();
        await Assert.That(server.IsActive).IsFalse();
        await Assert.That(await RetryHelper.WaitUntilWithTimeoutAsync(
            () => !first.IsConnected && !second.IsConnected)).IsTrue();
    }

    [Test]
    public async Task ServerTracksConcurrentConnectionsAndDisconnections()
    {
        using ManagedTcpServer server = new(ipEndPoint);
        _ = server.StartAsync();
        var clients = Enumerable.Range(0, 12).Select(_ => new ManagedTcpClient(ipEndPoint)).ToArray();
        try
        {
            await ConnectAndVerifyBroadcast(server, clients);
            await Task.WhenAll(clients.Select(client => Task.Run(client.Dispose)));
            await Assert.That(await RetryHelper.WaitUntilWithTimeoutAsync(() => server.IsConnected, false)).IsFalse();
        }
        finally
        {
            foreach (var client in clients) { client.Dispose(); }
        }
    }

    private static async Task ConnectAndVerifyBroadcast(ManagedTcpServer server, ManagedTcpClient[] clients)
    {
        var received = clients.Select(client =>
        {
            TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            client.DataReceived += (_, _) => signal.TrySetResult();
            return signal.Task;
        }).ToArray();

        await Task.WhenAll(clients.Select(client => client.ConnectAsync()));
        await Assert.That(await RetryHelper.WaitUntilWithTimeoutAsync(() => server.IsConnected)).IsTrue();

        // Connecting can complete before the server has registered every client.
        var allReceived = Task.WhenAll(received);
        var timeout = Task.Delay(TimeSpan.FromSeconds(5));
        while (!allReceived.IsCompleted && !timeout.IsCompleted)
        {
            await server.SendAsync([42]);
            await Task.WhenAny(allReceived, Task.Delay(10));
        }
        await Assert.That(allReceived.IsCompletedSuccessfully).IsTrue();
    }

    [Test]
    public async Task SendAndReceiveData()
    {
        TaskCompletionSource<byte[]> tsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource sendTsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManagedTcpListener server = new(ipEndPoint);
        server.IncomingTcpClient += (object? sender, IncomingTcpClientEventArgs e) =>
        {
            e.TcpClient.SendAsync(Encoding.UTF8.GetBytes(TestData.Text)).ContinueWith(completedTask =>
            {
                if (completedTask.IsFaulted)
                {
                    sendTsc.TrySetException(completedTask.Exception!.InnerExceptions);
                    return;
                }

                if (completedTask.IsCanceled)
                {
                    sendTsc.TrySetCanceled();
                    return;
                }

                sendTsc.TrySetResult();
            }, TaskScheduler.Default);
        };
        server.ErrorOccurred += (object? sender, ErrorOccurredEventArgs e) =>
        {
            Assert.Fail(e.Message);
        };
        var serverTask = Task.Run(() => server.StartListenAsync());

        using ManagedTcpClient client = new(ipEndPoint);
        client.DataReceived += (object? sender, DataReceivedEventArgs e) =>
        {
            tsc.TrySetResult(e.Data);
        };
        client.ErrorOccurred += (object? sender, ErrorOccurredEventArgs e) =>
        {
            Assert.Fail(e.Message);
        };

        await RetryHelper.WaitUntilWithTimeoutAsync(() => server.IsListening);
        await client.ConnectAsync();

        var data = await tsc.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await sendTsc.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.That(data).IsEquivalentTo(Encoding.UTF8.GetBytes(TestData.Text));
    }

    [Test]
    public async Task ServerPortInUseTest()
    {
        using ManagedTcpListener server1 = new(ipEndPoint);
        _ = server1.StartListenAsync();

        await Assert.That(async () =>
        {
            using ManagedTcpListener server2 = new(ipEndPoint);
            _ = server2.StartListenAsync();
            await Task.CompletedTask;
        }).Throws<SocketException>();
    }

    [Test]
    public async Task ConnectAndReconnectTest()
    {
        TaskCompletionSource<byte[]> tsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource sendTsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManagedTcpListener server = new(ipEndPoint);
        server.IncomingTcpClient += (object? sender, IncomingTcpClientEventArgs e) =>
        {
            e.TcpClient.SendAsync(Encoding.UTF8.GetBytes(TestData.Text)).ContinueWith(completedTask =>
            {
                if (completedTask.IsFaulted)
                {
                    sendTsc.TrySetException(completedTask.Exception!.InnerExceptions);
                    return;
                }

                if (completedTask.IsCanceled)
                {
                    sendTsc.TrySetCanceled();
                    return;
                }

                sendTsc.TrySetResult();
            }, TaskScheduler.Default);
        };
        server.ErrorOccurred += (object? sender, ErrorOccurredEventArgs e) =>
        {
            Assert.Fail(e.Message);
        };
        var serverTask = Task.Run(() => server.StartListenAsync());

        ManagedTcpClient client = new(ipEndPoint);
        client.DataReceived += (object? sender, DataReceivedEventArgs e) =>
        {
            tsc.TrySetResult(e.Data);
        };
        client.ErrorOccurred += (object? sender, ErrorOccurredEventArgs e) =>
        {
            Assert.Fail(e.Message);
        };
        await client.ConnectAsync();

        var data = await tsc.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await sendTsc.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(data).IsEquivalentTo(Encoding.UTF8.GetBytes(TestData.Text));
        client.Dispose();

        tsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        sendTsc = new(TaskCreationOptions.RunContinuationsAsynchronously);

        client = new(ipEndPoint);
        client.DataReceived += (object? sender, DataReceivedEventArgs e) =>
        {
            tsc.TrySetResult(e.Data);
        };
        client.ErrorOccurred += (object? sender, ErrorOccurredEventArgs e) =>
        {
            Assert.Fail(e.Message);
        };
        await client.ConnectAsync();

        data = await tsc.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await sendTsc.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(data).IsEquivalentTo(Encoding.UTF8.GetBytes(TestData.Text));
        client.Dispose();
    }

    [Test]
    public async Task ServerFailedTest()
    {
        using ManagedTcpListener server = new(ipEndPoint);
        var errorTcsS = new TaskCompletionSource<ErrorEventCode>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.IncomingTcpClient += (object? sender, IncomingTcpClientEventArgs e) =>
        {
            e.TcpClient.Dispose();
        };
        server.ErrorOccurred += (object? sender, ErrorOccurredEventArgs e) =>
        {
            errorTcsS.TrySetResult(e.ErrorCode);
        };
        var serverTask = server.StartListenAsync();

        using ManagedTcpClient client = new(ipEndPoint);
        var errorTcsC = new TaskCompletionSource<ErrorEventCode>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dataReceived = false;
        client.DataReceived += (object? sender, DataReceivedEventArgs e) =>
        {
            dataReceived = true;
        };
        client.ErrorOccurred += (object? sender, ErrorOccurredEventArgs e) =>
        {
            errorTcsC.TrySetResult(e.ErrorCode);
        };
        await client.ConnectAsync();

        await RetryHelper.WaitUntilWithTimeoutAsync(() => client.IsConnected, false);

        await Assert.That(async () =>
        {
            await client.SendAsync(Encoding.UTF8.GetBytes(TestData.Text));
        }).Throws<InvalidOperationException>();

        var errorCode = await errorTcsC.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(errorCode).IsEqualTo(ErrorEventCode.ConnectionLost);
        await Assert.That(dataReceived).IsFalse();
    }

    [Test]
    public async Task NoServerTest()
    {
        using ManagedTcpClient client = new(ipEndPoint);

        await Assert.That(async () =>
        {
            await client.ConnectAsync(250);
        }).Throws<TimeoutException>();
    }

    [Test]
    public async Task StartAndStopSendAndReceiveData()
    {
        TaskCompletionSource<byte[]> tsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource sendTsc = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManagedTcpListener server = new(ipEndPoint);

        var serverTask = server.StartListenAsync();
        server.Stop();
        await serverTask;

        server.IncomingTcpClient += (object? sender, IncomingTcpClientEventArgs e) =>
        {
            e.TcpClient.SendAsync(Encoding.UTF8.GetBytes(TestData.Text)).ContinueWith(completedTask =>
            {
                if (completedTask.IsFaulted)
                {
                    sendTsc.TrySetException(completedTask.Exception!.InnerExceptions);
                    return;
                }

                if (completedTask.IsCanceled)
                {
                    sendTsc.TrySetCanceled();
                    return;
                }

                sendTsc.TrySetResult();
            }, TaskScheduler.Default);
        };
        server.ErrorOccurred += (object? sender, ErrorOccurredEventArgs e) =>
        {
            Assert.Fail(e.Message);
        };
        _ = server.StartListenAsync();
        await RetryHelper.WaitUntilWithTimeoutAsync(() => server.IsListening);

        using ManagedTcpClient client = new(ipEndPoint);
        client.DataReceived += (object? sender, DataReceivedEventArgs e) =>
        {
            tsc.TrySetResult(e.Data);
        };
        client.ErrorOccurred += (object? sender, ErrorOccurredEventArgs e) =>
        {
            Assert.Fail(e.Message);
        };
        await client.ConnectAsync();

        var data = await tsc.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await sendTsc.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.That(data).IsEquivalentTo(Encoding.UTF8.GetBytes(TestData.Text));
    }
}
