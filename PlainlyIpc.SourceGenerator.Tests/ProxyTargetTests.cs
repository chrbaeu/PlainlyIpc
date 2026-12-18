using Microsoft.CodeAnalysis;

namespace PlainlyIpc.SourceGenerator.Tests;

internal sealed class ProxyTargetTests
{
    [Test]
    [Arguments("class Proxy : IService { }", "PIPC005")]
    [Arguments("static partial class Proxy { }", "PIPC005")]
    [Arguments("partial class Proxy { }", "PIPC006")]
    [Arguments("interface Proxy<T> { }", "PIPC009")]
    [Arguments("partial class Proxy<T> : IService { }", "PIPC009")]
    [Arguments("partial class Proxy : IService, IOther { }", "PIPC006")]
    [Arguments("partial class Proxy : IRead { int IRead.Read() => 1; public Task<int> ReadAsync() => Task.FromResult(1); }", "PIPC007")]
    public async Task ReportsInvalidProxyTarget(string declaration, string id)
    {
        var result = GeneratorTestHelper.Run($$"""
            using System.Threading.Tasks;
            using PlainlyIpc.SourceGenerator;
            public interface IService { }
            public interface IOther { }
            public interface IRead { int Read(); }
            [GenerateProxy]
            public {{declaration}}
            """);

        await GeneratorTestHelper.AssertDiagnostic(result, id, id == "PIPC007" ? "Read" : "Proxy");
        await Assert.That(result.GeneratedSources.Single().HintName).IsEqualTo("GenerateProxyAttribute.g.cs");
    }

    [Test]
    [Arguments("public int ipcHandler;", "PIPC010", "ipcHandler")]
    [Arguments("public int ipcHandler => 0;", "PIPC010", "ipcHandler")]
    [Arguments("private Proxy(Handler? handler) { }", "PIPC011", "Proxy")]
    [Arguments("public T Echo<T>(T value) => value;", "PIPC012", "Echo")]
    [Arguments("public int Echo => 1;", "PIPC012", "Echo")]
    [Arguments("public int EchoAsync => 1;", "PIPC007", "Echo")]
    public async Task DetectsConflictsAcrossPartialDeclarations(string member, string id, string identifier)
    {
        var result = GeneratorTestHelper.Run("""
            using PlainlyIpc.SourceGenerator;
            public interface IService { U Echo<U>(U value) => value; }
            [GenerateProxy]
            public partial class Proxy : IService { }
            """, partialSource: $$"""
            #nullable enable
            using Handler = PlainlyIpc.Interfaces.IIpcHandler;
            public partial class Proxy { {{member}} }
            """);

        await GeneratorTestHelper.AssertDiagnostic(result, id, identifier);
        var file = result.Diagnostics.Single().Location.GetLineSpan().Path;
        await Assert.That(file).IsEqualTo(id == "PIPC007" ? "Contracts.cs" : "Proxy.cs");
        await Assert.That(result.GeneratedSources.Any(s => s.HintName == "Proxy.g.cs")).IsFalse();
    }

    [Test]
    public async Task ReportsAllConflictsForOneProxy()
    {
        var result = GeneratorTestHelper.Run("""
            using PlainlyIpc.SourceGenerator;
            using PlainlyIpc.Interfaces;
            public interface IService { int Read(); }
            [GenerateProxy]
            public partial class Proxy : IService
            {
                private readonly IIpcHandler ipcHandler;
                public Proxy(IIpcHandler handler) => ipcHandler = handler;
                public int Read() => 1;
                public int ReadAsync() => 1;
            }
            """);
        var ids = result.Diagnostics.Select(d => d.Id).Order();
        await Assert.That(ids.SequenceEqual(["PIPC007", "PIPC010", "PIPC011", "PIPC012"])).IsTrue();
    }

    [Test]
    [Arguments("Read", "PIPC012")]
    [Arguments("ReadAsync", "PIPC007")]
    public async Task RejectsMethodsNamedLikeThePartialClass(string name, string id)
    {
        var result = GeneratorTestHelper.Run($$"""
            using PlainlyIpc.SourceGenerator;
            public interface IService { int Read(); }
            [GenerateProxy] public partial class {{name}} : IService { }
            """, expectedCompilerError: "CS0535");
        // PIPC007 points to the original method, PIPC012 to the class named Read.
        await GeneratorTestHelper.AssertDiagnostic(result, id, "Read");
    }

    [Test]
    public async Task AllowsDifferentOverloadsAndExplicitImplementations()
    {
        await GeneratorTestHelper.AssertGenerated("""
            using PlainlyIpc.SourceGenerator;
            public interface IService { int Read(int id); }
            [GenerateProxy]
            public partial class Proxy : IService
            {
                public Proxy(string text) { }
                public int Read(string text) => 0;
                public void Read(ref int id) { }
                int IService.Read(int id) => id;
            }
            """, "Proxy.g.cs", "Proxy");
    }

    [Test]
    [Arguments("public class Outer { [GenerateProxy] private interface IService { } }")]
    [Arguments("public class Outer<T> { [GenerateProxy] public interface IService { } }")]
    [Arguments("public class Outer { [GenerateProxy] public partial class Proxy : IBase { } }")]
    [Arguments("file class Outer { [GenerateProxy] public interface IService { } }")]
    public async Task RejectsUnsupportedTargetsAndStillGeneratesOtherProxies(string declaration)
    {
        var result = GeneratorTestHelper.Run($$"""
            using PlainlyIpc.SourceGenerator;
            [GenerateProxy] public interface IBase { }
            {{declaration}}
            """);
        await GeneratorTestHelper.AssertDiagnostic(result, "PIPC013");
        await Assert.That(result.GeneratedSources.Any(s => s.HintName == "IBase.g.cs")).IsTrue();
    }

    [Test]
    [Arguments("public", "public", Accessibility.Public)]
    [Arguments("internal", "public", Accessibility.Internal)]
    [Arguments("public", "protected internal", Accessibility.Internal)]
    public async Task UsesEffectiveVisibilityOfNestedInterface(string outer, string inner, Accessibility expected)
    {
        var proxy = await GeneratorTestHelper.AssertGenerated($$"""
            using PlainlyIpc.SourceGenerator;
            {{outer}} class Outer
            {
                [GenerateProxy] {{inner}} interface IService { int Read(); }
            }
            """, "Outer+IService.g.cs", "ServiceRemoteProxy");
        await Assert.That(proxy.DeclaredAccessibility).IsEqualTo(expected);
        await Assert.That(proxy.IsSealed).IsTrue();
    }
}
