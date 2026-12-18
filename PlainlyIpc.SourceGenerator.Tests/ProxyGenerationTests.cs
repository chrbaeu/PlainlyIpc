namespace PlainlyIpc.SourceGenerator.Tests;

internal sealed class ProxyGenerationTests
{
    [Test]
    public async Task GeneratesInternalProxyAttribute()
    {
        var result = GeneratorTestHelper.Run("");
        var attribute = result.GeneratedSources.Single(s => s.HintName == "GenerateProxyAttribute.g.cs");
        await Assert.That(attribute.SourceText.ToString().Contains("internal sealed class GenerateProxyAttribute")).IsTrue();
    }

    [Test]
    [Arguments("Task Send(string text);", "proxy.Send(\"hello\")")]
    [Arguments("int Add(int x, int y);", "proxy.AddAsync(1, 2)")]
    [Arguments("T Echo<T>(T value);", "proxy.EchoAsync<int>(42)")]
    [Arguments("Task @return(int @event);", "proxy.@return(@event: 1)")]
    [Arguments("Task Save(string ipcHandler, int plainlyRpcService);", "proxy.Save(\"a\", 1)")]
    [Arguments("T Create<T>() where T : class, new();", "proxy.CreateAsync<Consumer>()")]
    [Arguments("Task<T> Read<T>() where T : unmanaged;", "proxy.Read<int>()")]
    [Arguments("Task<T?> Read<T>() where T : struct;", "proxy.Read<int>()")]
    [Arguments("T Copy<T,U>(T x) where T : U where U : class;", "proxy.CopyAsync<string,object>(\"a\")")]
    [Arguments("Task<T> Read<T>() where T : System.Exception, System.IComparable, new();", "Task.CompletedTask")]
    [Arguments("Task Save(int limit = 100, bool overwrite = false);", "proxy.Save()")]
    [Arguments("int Read(string text = \"a\\\"b\", char separator = '\\n');", "proxy.ReadAsync()")]
    [Arguments("Task Save(decimal amount = 1.5m, float scale = 1.25f, double x = double.NaN);", "proxy.Save()")]
    [Arguments("Task Read(System.DayOfWeek day = System.DayOfWeek.Friday, System.Guid id = default);", "proxy.Read()")]
    [Arguments("Task Save<T>(T value = default);", "proxy.Save<int>()")]
    [Arguments("int Read(int id); Task<int> ReadAsync(string name);", "proxy.ReadAsync(1)")]
    [Arguments("Task Read(); Task ReadAsync();", "proxy.ReadAsync()")]
    [Arguments("static int Version => 1; Task Run();", "proxy.Run()")]
    [Arguments("void Save(int x); void Save(int x, int y); void Save<T>(T x);", "proxy.SaveAsync<string>(\"a\")")]
    public async Task GeneratesCallableProxy(string methods, string call)
    {
        var result = GeneratorTestHelper.Run($$"""
            using PlainlyIpc.SourceGenerator;
            using System.Threading.Tasks;
            namespace Demo;
            [GenerateProxy]
            public interface IService { {{methods}} }
            public class Consumer
            {
                public Task Run(ServiceRemoteProxy proxy) => {{call}};
            }
            """);

        await Assert.That(result.Diagnostics.Length).IsEqualTo(0);
        await Assert.That(result.GeneratedSources.Any(s => s.HintName == "Demo.IService.g.cs")).IsTrue();
    }

    [Test]
    public async Task PreservesNullableAnnotationsAndConstraints()
    {
        var result = GeneratorTestHelper.Run("""
            #nullable enable
            using PlainlyIpc.SourceGenerator;
            using System.Threading.Tasks;
            [GenerateProxy]
            public interface IService
            {
                Task<string?[]?> Search(string? filter = null);
                Task<string?>? Find();
                T? Get<T>() where T : class?;
                void Store<T>(T value) where T : notnull;
            }
            """);
        var code = result.GeneratedSources.Single(s => s.HintName == "IService.g.cs").SourceText.ToString();
        await Assert.That(code.Contains("Task<string?[]?> Search(string? filter = null)")).IsTrue();
        await Assert.That(code.Contains("Task<string?>? Find()")).IsTrue();
        await Assert.That(code.Contains("Task<T?> GetAsync<T>() where T : class?")).IsTrue();
        await Assert.That(code.Contains("where T : notnull")).IsTrue();
    }

    [Test]
    public async Task ResolvesClosedInterfaceAndFrameworkTypesDespiteLocalNames()
    {
        var result = GeneratorTestHelper.Run("""
            using PlainlyIpc.SourceGenerator;
            namespace Demo;
            public class Task { }
            public class IIpcHandler { }
            public class ObsoleteAttribute { }
            public interface IRepository<T> { T Get(int id = 42); }
            [GenerateProxy]
            public partial class CustomerProxy : IRepository<string> { }
            public class Consumer
            {
                public System.Threading.Tasks.Task<string> Run(PlainlyIpc.Interfaces.IIpcHandler handler)
                    => new CustomerProxy(handler).GetAsync();
            }
            """);
        await Assert.That(result.Diagnostics.Length).IsEqualTo(0);
    }

    [Test]
    public async Task GeneratesPartialClassWithInheritedMethods()
    {
        var result = GeneratorTestHelper.Run("""
            using PlainlyIpc.SourceGenerator;
            namespace Demo;
            public interface IBase { int Read(); }
            public interface IService : IBase { void Save(); }
            [GenerateProxy]
            public partial class CustomProxy : IService { }
            """);

        await Assert.That(result.Diagnostics.Length).IsEqualTo(0);
        await Assert.That(result.GeneratedSources.Any(s => s.HintName == "Demo.CustomProxy.g.cs")).IsTrue();
    }
}
