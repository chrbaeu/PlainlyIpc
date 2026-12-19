using Microsoft.CodeAnalysis;

namespace PlainlyIpc.SourceGenerator.Tests;

internal sealed class ProxyDiagnosticTests
{
    [Test]
    [Arguments("ValueTask Read();", "PIPC001", "Read")]
    [Arguments("ValueTask<int> Read();", "PIPC001", "Read")]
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
            public unsafe interface IService
            {
                {{member}}
            }
            """);

        await GeneratorTestHelper.AssertDiagnostic(result, id, identifier);
        var span = result.Diagnostics.Single().Location.GetLineSpan();
        await Assert.That(span.Path).IsEqualTo("Contracts.cs");
        await Assert.That(span.StartLinePosition.Line).IsEqualTo(6);
        await Assert.That(span.StartLinePosition.Character).IsEqualTo(4 + member.IndexOf(identifier, StringComparison.Ordinal));
        await Assert.That(result.GeneratedSources.Any(s => s.HintName == "IService.g.cs")).IsFalse();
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
        var names = result.GeneratedSources.Select(s => s.HintName).ToArray();
        await Assert.That(names.Contains("IGood.g.cs")).IsTrue();
        await Assert.That(names.Contains("IBad.g.cs")).IsFalse();
    }
}
