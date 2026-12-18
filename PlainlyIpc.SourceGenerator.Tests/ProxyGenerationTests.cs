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
