using Microsoft.CodeAnalysis;

namespace PlainlyIpc.SourceGenerator.Tests;

internal sealed class ProxyDiagnosticTests
{
    [Test]
    [Arguments("void Update(ref int value);", "PIPC003", "value")]
    [Arguments("void Read(out int value);", "PIPC003", "value")]
    [Arguments("void Save(in int value);", "PIPC003", "value")]
    [Arguments("void Save(Span<int> values);", "PIPC003", "values")]
    [Arguments("void Save(ReadOnlySpan<int> values);", "PIPC003", "values")]
    [Arguments("void Save(int* pointer);", "PIPC003", "pointer")]
    [Arguments("void Save(delegate*<void> callback);", "PIPC003", "callback")]
    [Arguments("string Name { get; set; }", "PIPC004", "Name")]
    [Arguments("event Action Changed;", "PIPC004", "Changed")]
    [Arguments("string this[int index] { get; }", "PIPC004", "this")]
    [Arguments("static abstract void Run();", "PIPC004", "Run")]
    [Arguments("int Read(); Task<int> ReadAsync();", "PIPC007", "Read")]
    [Arguments("T Read<T>(T x); Task<U> ReadAsync<U>(U y);", "PIPC007", "Read")]
    [Arguments("ref int Read();", "PIPC008", "Read")]
    [Arguments("ref readonly int Read();", "PIPC008", "Read")]
    [Arguments("Span<int> Read();", "PIPC008", "Read")]
    [Arguments("int* Read();", "PIPC008", "Read")]
    public async Task ReportsInvalidMemberAtDeclaration(string member, string id, string identifier)
    {
        var result = GeneratorTestHelper.Run($$"""
            using System;
            using System.Threading.Tasks;
            using PlainlyIpc.SourceGenerator;
            [GenerateProxy]
            public unsafe interface IService { {{member}} }
            """);

        var diagnostic = result.Diagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo(id);
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert.That(diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan)).IsEqualTo(identifier);
        await Assert.That(result.GeneratedSources.Any(s => s.HintName == "IService.g.cs")).IsFalse();
    }

    [Test]
    [Arguments("class Proxy : IService { }", "PIPC005")]
    [Arguments("static partial class Proxy { }", "PIPC005")]
    [Arguments("partial class Proxy { }", "PIPC006")]
    [Arguments("interface Proxy<T> { }", "PIPC009")]
    [Arguments("partial class Proxy<T> : IService { }", "PIPC009")]
    [Arguments("partial class Proxy : IService, IOther { }", "PIPC006")]
    [Arguments("partial class Proxy : IRead { public int Read() => 1; public Task<int> ReadAsync() => Task.FromResult(1); }", "PIPC007")]
    public async Task ReportsInvalidProxyClass(string declaration, string id)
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

        var diagnostic = result.Diagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo(id);
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert.That(diagnostic.Location.IsInSource).IsTrue();
        await Assert.That(result.GeneratedSources.Any(s => s.HintName == "Proxy.g.cs")).IsFalse();
    }

    [Test]
    [Arguments("ValueTask")]
    [Arguments("ValueTask<int>")]
    public async Task ReportsUnsupportedReturnTypeAtMethodName(string returnType)
    {
        var result = GeneratorTestHelper.Run($$"""
            using PlainlyIpc.SourceGenerator;
            using System.Threading.Tasks;
            [GenerateProxy]
            public interface IService
            {
                {{returnType}} Read();
            }
            """);

        var diagnostic = result.Diagnostics.Single();
        var span = diagnostic.Location.GetLineSpan();
        await Assert.That(diagnostic.Id).IsEqualTo("PIPC001");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert.That(span.Path).IsEqualTo("Contracts.cs");
        await Assert.That(span.StartLinePosition.Line).IsEqualTo(5);
        await Assert.That(span.StartLinePosition.Character).IsEqualTo(5 + returnType.Length);
    }

    [Test]
    public async Task IdentifiesBothAmbiguousOverloadsIncludingInheritedMethod()
    {
        var result = GeneratorTestHelper.Run("""
            using PlainlyIpc.SourceGenerator;
            public interface IBase { void Save(int id); }
            [GenerateProxy]
            public interface IService : IBase { void Save(string name); }
            """);

        var lines = result.Diagnostics.Select(d => d.Location.GetLineSpan().StartLinePosition.Line).Order();
        await Assert.That(lines.SequenceEqual([1, 3])).IsTrue();
        foreach (var diagnostic in result.Diagnostics)
        {
            await Assert.That(diagnostic.Id).IsEqualTo("PIPC002");
            await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        }
    }

    [Test]
    public async Task ReportsMultipleErrorsAndStillGeneratesUnrelatedProxy()
    {
        var result = GeneratorTestHelper.Run("""
            using PlainlyIpc.SourceGenerator;
            using System.Threading.Tasks;
            [GenerateProxy]
            public interface IBad { ValueTask Read(); void Save(int id); void Save(string name); }
            [GenerateProxy]
            public interface IGood { Task Run(); }
            """);

        var ids = result.Diagnostics.Select(d => d.Id).Order();
        await Assert.That(ids.SequenceEqual(["PIPC001", "PIPC002", "PIPC002"])).IsTrue();
        var names = result.GeneratedSources.Select(s => s.HintName);
        await Assert.That(names.Contains("IGood.g.cs")).IsTrue();
        await Assert.That(names.Contains("IBad.g.cs")).IsFalse();
    }
}
