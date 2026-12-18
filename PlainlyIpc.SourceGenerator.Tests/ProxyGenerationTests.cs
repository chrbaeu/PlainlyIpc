using Microsoft.CodeAnalysis;

namespace PlainlyIpc.SourceGenerator.Tests;

internal sealed class ProxyGenerationTests
{
    [Test]
    public async Task GeneratesInternalProxyAttribute()
    {
        var attribute = await GeneratorTestHelper.AssertGenerated("", "GenerateProxyAttribute.g.cs",
            "PlainlyIpc.SourceGenerator.GenerateProxyAttribute");
        await Assert.That(attribute.DeclaredAccessibility).IsEqualTo(Accessibility.Internal);
        await Assert.That(attribute.IsSealed).IsTrue();
    }

    [Test]
    [Arguments("Task Send(string text);", "proxy.Send(\"hello\")")]
    [Arguments("int Add(int x, int y);", "proxy.AddAsync(1, 2)")]
    [Arguments("T Echo<T>(T value);", "proxy.EchoAsync<int>(42)")]
    public async Task GeneratesCallableMethods(string methods, string call) => await CompileConsumer(methods, call);

    [Test]
    [Arguments("Task @return(int @event);", "proxy.@return(@event: 1)")]
    [Arguments("Task Save(string ipcHandler, int plainlyRpcService);", "proxy.Save(\"a\", 1)")]
    public async Task HandlesIdentifierConflicts(string methods, string call) => await CompileConsumer(methods, call);

    [Test]
    [Arguments("T Create<T>() where T : class, new();", "proxy.CreateAsync<Consumer>()")]
    [Arguments("Task<T> Read<T>() where T : unmanaged;", "proxy.Read<int>()")]
    [Arguments("Task<T?> Read<T>() where T : struct;", "proxy.Read<int>()")]
    [Arguments("T Copy<T,U>(T x) where T : U where U : class;", "proxy.CopyAsync<string,object>(\"a\")")]
    [Arguments("Task<T> Read<T>() where T : System.Exception, System.IComparable, new();", "proxy.Read<TestException>()")]
    public async Task PreservesGenericConstraints(string methods, string call) => await CompileConsumer(methods, call, """
        public sealed class TestException : System.Exception, System.IComparable
        {
            public int CompareTo(object other) => 0;
        }
        """);

    [Test]
    [Arguments("Task Save(int limit = 100, bool overwrite = false);", "proxy.Save()")]
    [Arguments("int Read(string text = \"a\\\"b\", char separator = '\\n');", "proxy.ReadAsync()")]
    [Arguments("Task Save(decimal amount = 1.5m, float scale = 1.25f, double x = double.NaN);", "proxy.Save()")]
    [Arguments("Task Read(System.DayOfWeek day = System.DayOfWeek.Friday, System.Guid id = default);", "proxy.Read()")]
    [Arguments("Task Save<T>(T value = default);", "proxy.Save<int>()")]
    public async Task PreservesOptionalParameters(string methods, string call)
    {
        var proxy = await CompileConsumer(methods, call);
        var contract = proxy.Interfaces.Single().GetMembers().OfType<IMethodSymbol>().Single();
        foreach (var method in proxy.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary))
        {
            await Assert.That(method.Parameters.Length).IsEqualTo(contract.Parameters.Length);
            foreach (var parameter in method.Parameters)
            {
                var original = contract.Parameters[parameter.Ordinal];
                await Assert.That(parameter.HasExplicitDefaultValue).IsTrue();
                await Assert.That(parameter.ExplicitDefaultValue).IsEqualTo(original.ExplicitDefaultValue);
            }
        }
    }

    [Test]
    [Arguments("int Read(int id); Task<int> ReadAsync(string name);", "proxy.ReadAsync(1)")]
    [Arguments("Task Read(); Task ReadAsync();", "proxy.ReadAsync()")]
    [Arguments("void Save(int x); void Save(int x, int y); void Save<T>(T x);", "proxy.SaveAsync<string>(\"a\")")]
    public async Task SupportsValidOverloads(string methods, string call) => await CompileConsumer(methods, call);

    [Test]
    public async Task IgnoresStaticMembers()
    {
        var proxy = await CompileConsumer("static int Version => 1; Task Run();", "proxy.Run()");
        await Assert.That(proxy.GetMembers("Version").Length).IsEqualTo(0);
    }

    private static Task<INamedTypeSymbol> CompileConsumer(string methods, string call, string extraTypes = "") =>
        GeneratorTestHelper.AssertGenerated($$"""
            using PlainlyIpc.SourceGenerator;
            using System.Threading.Tasks;
            namespace Demo;
            {{extraTypes}}
            [GenerateProxy]
            public interface IService { {{methods}} }
            public class Consumer
            {
                public Task Run(ServiceRemoteProxy proxy) => {{call}};
            }
            """, "Demo.IService.g.cs", "Demo.ServiceRemoteProxy");

    [Test]
    public async Task PreservesNullableAnnotationsAndConstraints()
    {
        var proxy = await GeneratorTestHelper.AssertGenerated("""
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
            """, "IService.g.cs", "ServiceRemoteProxy");
        IMethodSymbol Method(string name) => proxy.GetMembers(name).OfType<IMethodSymbol>().Single();
        foreach (var name in new[] { "Search", "Find" })
        {
            var original = proxy.Interfaces.Single().GetMembers(name).OfType<IMethodSymbol>().Single();
            await Assert.That(SymbolEqualityComparer.IncludeNullability.Equals(original.ReturnType, Method(name).ReturnType)).IsTrue();
        }
        var filter = Method("Search").Parameters.Single();
        await Assert.That(filter.NullableAnnotation).IsEqualTo(NullableAnnotation.Annotated);
        await Assert.That(filter.HasExplicitDefaultValue).IsTrue();
        await Assert.That(filter.ExplicitDefaultValue).IsNull();
        var get = Method("GetAsync");
        await Assert.That(get.TypeParameters.Single().ReferenceTypeConstraintNullableAnnotation).IsEqualTo(NullableAnnotation.Annotated);
        await Assert.That(((INamedTypeSymbol)get.ReturnType).TypeArgumentNullableAnnotations.Single()).IsEqualTo(NullableAnnotation.Annotated);
        await Assert.That(Method("StoreAsync").TypeParameters.Single().HasNotNullConstraint).IsTrue();
    }

    [Test]
    public async Task PreservesMixedNullableContextsWithWarningsAsErrors()
    {
        await GeneratorTestHelper.AssertGenerated("""
            using PlainlyIpc.SourceGenerator;
            #nullable disable
            public interface IBase { string Legacy(string value); }
            #nullable enable
            [GenerateProxy] public interface IService : IBase { string? Find(string? key); }
            public class Consumer
            {
                public async System.Threading.Tasks.Task<string> Run(ServiceRemoteProxy proxy)
                {
                    await proxy.LegacyAsync(null);
                    return await proxy.FindAsync(null) ?? "";
                }
            }
            """, "IService.g.cs", "ServiceRemoteProxy");
    }

    [Test]
    public async Task ResolvesClosedInterfaceAndFrameworkTypesDespiteLocalNames()
    {
        await GeneratorTestHelper.AssertGenerated("""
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
            """, "Demo.CustomerProxy.g.cs", "Demo.CustomerProxy");
    }

    [Test]
    public async Task GeneratesPartialClassWithInheritedMethods()
    {
        await GeneratorTestHelper.AssertGenerated("""
            using PlainlyIpc.SourceGenerator;
            namespace Demo;
            public interface IBase { int Read(); }
            public interface IService : IBase { void Save(); }
            [GenerateProxy]
            public partial class CustomProxy : IService { }
            """, "Demo.CustomProxy.g.cs", "Demo.CustomProxy");
    }
}
