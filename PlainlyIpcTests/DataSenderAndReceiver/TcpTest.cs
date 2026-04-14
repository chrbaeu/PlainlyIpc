using PlainlyIpc.Tcp;
using System.Net;
using System.Net.Sockets;

namespace PlainlyIpcTests.Tcp;

public class TcpTest
{
    private readonly IPEndPoint ipEndPoint = ConnectionAddressFactory.GetIpEndPoint();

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
