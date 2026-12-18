using Microsoft.CodeAnalysis;

namespace PlainlyIpc.SourceGenerator.Tests;

internal sealed class ProxyDiagnosticTests
{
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
