using PlainlyIpc.Tcp;
using PlainlyIpc.Tests.Rpc.Services;

namespace PlainlyIpc.Tests.Rpc;

internal sealed class RpcProxyTests
{
    private IIpcHandler? server;
    private IIpcHandler? client;

    private async Task<IRpcTestService> ConnectAsync(Transport transport)
    {
        JsonObjectConverter converter = new();
        converter.AddInterfaceImplementation<ITestDataModel, TestDataModel>();
        var endpoint = new TestEndpoint(transport, new IpcFactory(converter));
        server = await endpoint.CreateServer();
        server.RegisterService<IRpcTestService>(new RpcTestService());
        client = await endpoint.CreateClient();

        // Exercise both the generated class and the user-declared partial class.
        return transport == Transport.Tcp
            ? new RpcTestServiceRemoteProxy(client)
            : new MyRpcTestServiceRemoteProxy(client);
    }

    [After(Test)]
    public void DisposeHandlers()
    {
        client?.Dispose();
        server?.Dispose();
    }

    [Test]
    [Arguments(Transport.Tcp)]
    [Arguments(Transport.NamedPipe)]
    public async Task BasicFunctions(Transport transport)
    {
        var proxy = await ConnectAsync(transport);
        if (proxy is RpcTestServiceRemoteProxy tcp)
        {
            await Assert.That(await tcp.AddAsync(4, 5)).IsEqualTo(9);
            await tcp.NoResultOpAsync(4);
            await Assert.That(await tcp.ConvertAsync(4, 5)).IsNotEmpty();
        }
        else
        {
            var pipe = (MyRpcTestServiceRemoteProxy)proxy;
            await Assert.That(await pipe.AddAsync(4, 5)).IsEqualTo(9);
            await pipe.NoResultOpAsync(4);
            await Assert.That(await pipe.ConvertAsync(4, 5)).IsNotEmpty();
        }

        await Assert.That(proxy.Add(4, 5)).IsEqualTo(9);
        proxy.NoResultOp(4);
        await Assert.That(proxy.Convert(4, 5)).IsNotEmpty();
    }

    [Test]
    [Arguments(Transport.Tcp)]
    [Arguments(Transport.NamedPipe)]
    public async Task GenericFunctions(Transport transport)
    {
        var proxy = await ConnectAsync(transport);
        Task<T> GenericAsync<T>(T value) => proxy is RpcTestServiceRemoteProxy tcp
            ? tcp.GenericAsync(value)
            : ((MyRpcTestServiceRemoteProxy)proxy).GenericAsync(value);

        await Assert.That(await GenericAsync(TestData.Text)).IsEqualTo(TestData.Text);
        await Assert.That(await GenericAsync(TestData.Dict)).IsEquivalentTo(TestData.Dict);
        await Assert.That(await GenericAsync(TestData.Model)).IsEqualTo(TestData.Model);
        await Assert.That(proxy.Generic(TestData.Text)).IsEqualTo(TestData.Text);
        await Assert.That(proxy.Generic(TestData.Dict)).IsEquivalentTo(TestData.Dict);
        await Assert.That(proxy.Generic(TestData.Model)).IsEqualTo(TestData.Model);
    }

    [Test]
    [Arguments(Transport.Tcp)]
    [Arguments(Transport.NamedPipe)]
    public async Task AsyncFunctions(Transport transport)
    {
        var proxy = await ConnectAsync(transport);
        await Assert.That(await proxy.Sum([4, 5])).IsEqualTo(9);
        await proxy.GetTask();
    }

    [Test]
    [Arguments(Transport.Tcp)]
    [Arguments(Transport.NamedPipe)]
    public async Task Exceptions(Transport transport)
    {
        var proxy = await ConnectAsync(transport);
        await Assert.That(() => proxy is RpcTestServiceRemoteProxy tcp
            ? tcp.ThrowErrorAsync("")
            : ((MyRpcTestServiceRemoteProxy)proxy).ThrowErrorAsync("")).Throws<RemoteException>();
        await Assert.That(() => proxy.ThrowError("")).Throws<RemoteException>();
    }

    [Test]
    [Arguments(Transport.Tcp)]
    [Arguments(Transport.NamedPipe)]
    public async Task InterfaceRoundtrip(Transport transport)
    {
        var proxy = await ConnectAsync(transport);
        await Assert.That(await proxy.Roundtrip(TestData.Model)).IsEqualTo(TestData.Model);
    }

    [Test]
    public async Task ConstrainedMethodUsesOptionalDefaultAndReturnsNull()
    {
        var proxy = (RpcTestServiceRemoteProxy)await ConnectAsync(Transport.Tcp);
        await Assert.That(await proxy.Echo("hello")).IsEqualTo("hello");
        await Assert.That(await proxy.Echo("hello", discard: true)).IsNull();
    }

    [Test]
    public async Task ProxyEscapesKeywordIdentifiers()
    {
        var proxy = (RpcTestServiceRemoteProxy)await ConnectAsync(Transport.Tcp);
        await Assert.That(await proxy.@return(@event: 9, @await: 4)).IsEqualTo(5);
    }

    [Test]
    public async Task RpcResultsAndErrorsOnlyReachTheCaller()
    {
        var address = ConnectionAddressFactory.GetIpEndPoint();
        var factory = new IpcFactory();
        using var tcpServer = await factory.CreateTcpIpcServer(address);
        tcpServer.RegisterService<IRpcTestService>(new RpcTestService());
        using var caller = await factory.CreateTcpIpcClient(address);
        var proxy = new RpcTestServiceRemoteProxy(caller);
        using ManagedTcpClient observer = new(address);
        TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<byte[]> firstFrame = new(TaskCreationOptions.RunContinuationsAsynchronously);
        tcpServer.MessageReceived += (_, _) => ready.TrySetResult();
        observer.DataReceived += (_, e) => firstFrame.TrySetResult(e.Data);
        await observer.ConnectAsync();
        await observer.SendAsync([(byte)IpcMessageType.RawData, 1]);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.That(await proxy.AddAsync(4, 5)).IsEqualTo(9);
        await Assert.That(async () => { _ = await proxy.ThrowErrorAsync("test"); }).Throws<RemoteException>();

        // TCP preserves ordering: the broadcast must be the observer's first frame.
        await tcpServer.SendAsync(new byte[] { 42 });
        var frame = await firstFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(frame.SequenceEqual(new byte[] { (byte)IpcMessageType.RawData, 42 })).IsTrue();
    }
}
