using PlainlyIpc.Tcp;
using PlainlyIpc.Tests.Rpc.Services;
using System.Net;

namespace PlainlyIpc.Tests.Rpc;

internal sealed class RpcTestServiceProxyTcpTest
{
    private readonly IPEndPoint ipEndPoint = ConnectionAddressFactory.GetIpEndPoint();
    private IIpcHandler server = null!;
    private IIpcHandler client = null!;
    private RpcTestServiceRemoteProxy proxy = null!;

    [Before(Test)]
    public async Task InitializeAsync()
    {
        JsonObjectConverter converter = new();
        converter.AddInterfaceImplementation<ITestDataModel, TestDataModel>();
        IpcFactory ipcFactory = new(converter);
        server = await ipcFactory.CreateTcpIpcServer(ipEndPoint);
        server.RegisterService<IRpcTestService>(new RpcTestService());
        client = await ipcFactory.CreateTcpIpcClient(ipEndPoint);
        proxy = new(client);
    }

    [After(Test)]
    public Task DisposeAsync()
    {
        client?.Dispose();
        server?.Dispose();
        return Task.CompletedTask;
    }

    [Test]
    public async Task RpcResultsAndErrorsOnlyReachTheCaller()
    {
        using ManagedTcpClient observer = new(ipEndPoint);
        TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<byte[]> firstFrame = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.MessageReceived += (_, _) => ready.TrySetResult();
        observer.DataReceived += (_, e) => firstFrame.TrySetResult(e.Data);
        await observer.ConnectAsync();
        await observer.SendAsync([(byte)IpcMessageType.RawData, 1]);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.That(await proxy.AddAsync(4, 5)).IsEqualTo(9);
        await Assert.That(async () => { _ = await proxy.ThrowErrorAsync("test"); }).Throws<RemoteException>();

        // TCP preserves ordering: the broadcast must be the observer's first frame.
        await server.SendAsync(new byte[] { 42 });
        var frame = await firstFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That(frame.SequenceEqual(new byte[] { (byte)IpcMessageType.RawData, 42 })).IsTrue();
    }

    [Test]
    public async Task ConstrainedMethodUsesOptionalDefaultAndReturnsNull()
    {
        await Assert.That(await proxy.Echo("hello")).IsEqualTo("hello");
        await Assert.That(await proxy.Echo("hello", discard: true)).IsNull();
    }

    [Test]
    public async Task ProxyEscapesKeywordIdentifiers()
    {
        var result = await proxy.@return(@event: 9, @await: 4);
        await Assert.That(result).IsEqualTo(5);
    }

    [Test]
    public async Task BasicFunctionsTest()
    {
        var addResult = await proxy.AddAsync(4, 5);
        await Assert.That(addResult).IsEqualTo(9);

        await proxy.NoResultOpAsync(4);

        var convertResult = await proxy.ConvertAsync(4, 5);
        await Assert.That(convertResult).IsNotEmpty();

#pragma warning disable CS0618 // Type or member is obsolete
        addResult = proxy.Add(4, 5);
        await Assert.That(addResult).IsEqualTo(9);

        proxy.NoResultOp(4);

        convertResult = proxy.Convert(4, 5);
        await Assert.That(convertResult).IsNotEmpty();
#pragma warning restore CS0618 // Type or member is obsolete
    }

    [Test]
    public async Task GenericFunctionsTest()
    {
        var genericTextResult = await proxy.GenericAsync(TestData.Text);
        await Assert.That(genericTextResult).IsEqualTo(TestData.Text);

        var genericDictResult = await proxy.GenericAsync(TestData.Dict);
        await Assert.That(genericDictResult).IsEquivalentTo(TestData.Dict);

        var genericModelResult = await proxy.GenericAsync(TestData.Model);
        await Assert.That(genericModelResult).IsEqualTo(TestData.Model);

#pragma warning disable CS0618 // Type or member is obsolete
        genericTextResult = proxy.Generic(TestData.Text);
        await Assert.That(genericTextResult).IsEqualTo(TestData.Text);

        genericDictResult = proxy.Generic(TestData.Dict);
        await Assert.That(genericDictResult).IsEquivalentTo(TestData.Dict);

        genericModelResult = proxy.Generic(TestData.Model);
        await Assert.That(genericModelResult).IsEqualTo(TestData.Model);
#pragma warning restore CS0618 // Type or member is obsolete
    }

    [Test]
    public async Task AsyncFunctionsTest()
    {
        var sumResult = await proxy.Sum([4, 5]);
        await Assert.That(sumResult).IsEqualTo(9);

        await proxy.GetTask();
    }

    [Test]
    public async Task ExceptionsTest()
    {
        await Assert.That(async () =>
        {
            _ = await proxy.ThrowErrorAsync("");
        }).Throws<RemoteException>();

        await Assert.That(() =>
        {
#pragma warning disable CS0618 // Type or member is obsolete
            _ = proxy.ThrowError("");
#pragma warning restore CS0618 // Type or member is obsolete
        }).Throws<RemoteException>();
    }

    [Test]
    public async Task InterfaceTest()
    {
        var result = await proxy.Roundtrip(TestData.Model);
        await Assert.That(result).IsEqualTo(TestData.Model);
    }
}
