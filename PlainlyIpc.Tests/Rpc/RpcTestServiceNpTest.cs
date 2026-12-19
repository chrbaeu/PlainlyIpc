using PlainlyIpc.Tests.Rpc.Services;

namespace PlainlyIpc.Tests.Rpc;

internal sealed class RpcTestServiceNpTest
{
    private readonly string namedPipeName = ConnectionAddressFactory.GetNamedPipeName();
    private IIpcHandler server = null!;
    private IIpcHandler client = null!;

    [Before(Test)]
    public async Task InitializeAsync()
    {
        JsonObjectConverter converter = new();
        converter.AddInterfaceImplementation<ITestDataModel, TestDataModel>();
        IpcFactory ipcFactory = new(converter);
        server = await ipcFactory.CreateNamedPipeIpcServer(namedPipeName);
        server.RegisterService<IRpcTestService>(new RpcTestService());
        client = await ipcFactory.CreateNamedPipeIpcClient(namedPipeName);
    }

    [After(Test)]
    public Task DisposeAsync()
    {
        client?.Dispose();
        server?.Dispose();
        return Task.CompletedTask;
    }

    [Test]
    public async Task BasicFunctionsTest()
    {
        var addResult = await client.ExecuteRemote<IRpcTestService, int>(x => x.Add(4, 5));
        await Assert.That(addResult).IsEqualTo(9);

        await client.ExecuteRemote<IRpcTestService>(x => x.NoResultOp(4));

        var convertResult = await client.ExecuteRemote<IRpcTestService, IEnumerable<int>>(x => x.Convert(4, 5));
        await Assert.That(convertResult).IsNotEmpty();
    }

    [Test]
    public async Task GenericFunctionsTest()
    {
        var genericTextResult = await client.ExecuteRemote<IRpcTestService, string>(x => x.Generic(TestData.Text));
        await Assert.That(genericTextResult).IsEqualTo(TestData.Text);

        var genericDictResult = await client.ExecuteRemote<IRpcTestService, Dictionary<string, long>>(x => x.Generic(TestData.Dict));
        await Assert.That(genericDictResult).IsEquivalentTo(TestData.Dict);

        var genericModelResult = await client.ExecuteRemote<IRpcTestService, TestDataModel>(x => x.Generic(TestData.Model));
        await Assert.That(genericModelResult).IsEqualTo(TestData.Model);

        var guid = Guid.NewGuid();
        var genericGuidResult = await client.ExecuteRemote<IRpcTestService, Guid>(x => x.Generic(guid));
        await Assert.That(genericGuidResult).IsEqualTo(guid);
    }

    private interface IBaseService
    {
        int Read(int value);
    }

    private interface IOverloadedService : IBaseService
    {
        int Read(int first, int second);
        int Read<T>(T value);
        int Lookup(int id);
        int Lookup(string name);
    }

    private sealed class OverloadedService : IOverloadedService
    {
        int IBaseService.Read(int value) => value;
        public int Read(int first, int second) => first + second;
        public int Read<T>(T value) => 42;
        public int Lookup(int id) => id;
        public int Lookup(string name) => name.Length;
    }

    [Test]
    public async Task ResolvesInheritedExplicitAndOverloadedMethods()
    {
        server.RegisterService<IOverloadedService>(new OverloadedService());

        var inherited = await client.ExecuteRemote<IOverloadedService, int>(x => ((IBaseService)x).Read(7));
        var sum = await client.ExecuteRemote<IOverloadedService, int>(x => x.Read(2, 3));
        var generic = await client.ExecuteRemote<IOverloadedService, int>(x => x.Read<int>(7));

        await Assert.That(inherited).IsEqualTo(7);
        await Assert.That(sum).IsEqualTo(5);
        await Assert.That(generic).IsEqualTo(42);
    }

    [Test]
    public async Task RejectsAmbiguousOverloads()
    {
        server.RegisterService<IOverloadedService>(new OverloadedService());
        await Assert.That(() => client.ExecuteRemote<IOverloadedService, int>(x => x.Lookup(1)))
            .Throws<RemoteException>();
    }

    private interface INestedGenericService
    {
        T First<T>(Dictionary<string, List<T>> values);
    }

    private sealed class NestedGenericService : INestedGenericService
    {
        public T First<T>(Dictionary<string, List<T>> values) => values["items"][0];
    }

    [Test]
    public async Task NestedGenericParameterIsDeserializedWithConcreteType()
    {
        server.RegisterService<INestedGenericService>(new NestedGenericService());
        Dictionary<string, List<int>> values = new() { ["items"] = [42] };
        var result = await client.ExecuteRemote<INestedGenericService, int>(x => x.First(values));
        await Assert.That(result).IsEqualTo(42);
    }

    [Test]
    public async Task AsyncFunctionsTest()
    {
        int[] values = [4, 5];
        var sumResult = await client.ExecuteRemote<IRpcTestService, int>(x => x.Sum(values));
        await Assert.That(sumResult).IsEqualTo(9);

        await client.ExecuteRemote<IRpcTestService>(x => x.GetTask());
    }

    [Test]
    public async Task ExceptionsTest()
    {
        await Assert.That(async () =>
        {
            _ = await client.ExecuteRemote<IRpcTestService, int>(x => x.ThrowError(""));
        }).Throws<RemoteException>();
    }

    [Test]
    public async Task InterfaceTest()
    {
        var result = await client.ExecuteRemote<IRpcTestService, ITestDataModel>(x => x.Roundtrip(TestData.Model));
        await Assert.That(result).IsEqualTo(TestData.Model);
    }
}
