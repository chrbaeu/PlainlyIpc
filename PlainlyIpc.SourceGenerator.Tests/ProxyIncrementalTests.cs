using Microsoft.CodeAnalysis;

namespace PlainlyIpc.SourceGenerator.Tests;

internal sealed class ProxyIncrementalTests
{
    private const string Service = """
        using PlainlyIpc.SourceGenerator;
        [GenerateProxy]
        public interface IService { int Read(int id); void Save(); }
        """;
    private const string Contracts = Service + """

        [GenerateProxy]
        public interface IOther { T Echo<T>(T value); }
        """;
    private const string WithUnrelatedClass = Contracts + "\npublic class Unrelated { }";

    private static IncrementalStepRunReason[] ProxyOutputs(GeneratorRunResult result) =>
        result.TrackedOutputSteps.Values.SelectMany(steps => steps)
            .Where(step => step.Inputs.Any(input => input.Source.Name == "ProxyModel"))
            .SelectMany(step => step.Outputs.Select(output => output.Reason))
            .ToArray();

    [Test]
    [Arguments(WithUnrelatedClass)]
    [Arguments("// Comment\n" + WithUnrelatedClass)]
    [Arguments("\n" + WithUnrelatedClass)]
    [Arguments(Contracts + "\npublic class Unrelated { public int Id; }")]
    public async Task ReusesBothProxiesWhenContractsAreUnchanged(string source)
    {
        var first = GeneratorTestHelper.RunIncremental(WithUnrelatedClass);
        var second = GeneratorTestHelper.RunIncremental(source, first.Driver);

        var outputs = ProxyOutputs(second.Result);
        await Assert.That(outputs.Length).IsEqualTo(2);
        foreach (var reason in outputs)
        {
            await Assert.That(reason).IsEqualTo(IncrementalStepRunReason.Cached);
        }
    }

    [Test]
    [Arguments("int Read(int id);", "int Read(int key);")]
    [Arguments("int Read(int id);", "int Read(string id);")]
    [Arguments("int Read();", "long Read();")]
    [Arguments("int Read();", "int Read(); void Reset();")]
    [Arguments("int Read(); void Save();", "int Read();")]
    [Arguments("int Get(int n = 1);", "int Get(int n = 2);")]
    [Arguments("string Get();", "string? Get();")]
    [Arguments("T Get<T>() where T : class;", "T Get<T>() where T : class, new();")]
    public async Task RegeneratesOnlyChangedProxy(string before, string after)
    {
        static string Source(string methods) => "#nullable enable\n" + Contracts.Replace("int Read(int id); void Save();", methods, StringComparison.Ordinal);
        var first = GeneratorTestHelper.RunIncremental(Source(before));
        var second = GeneratorTestHelper.RunIncremental(Source(after), first.Driver);
        var outputs = ProxyOutputs(second.Result);
        await Assert.That(outputs.Length).IsEqualTo(2);
        await Assert.That(outputs.Contains(IncrementalStepRunReason.Modified)).IsTrue();
        await Assert.That(outputs.Contains(IncrementalStepRunReason.Cached)).IsTrue();

        // Identify the changed proxy independently of the order of Roslyn's tracked steps.
        bool Unchanged(string name) => first.Result.GeneratedSources.Single(s => s.HintName == name).SourceText
            .ContentEquals(second.Result.GeneratedSources.Single(s => s.HintName == name).SourceText);
        await Assert.That(Unchanged("IService.g.cs")).IsFalse();
        await Assert.That(Unchanged("IOther.g.cs")).IsTrue();
    }

    [Test]
    public async Task RemovingInterfaceRemovesOnlyItsProxy()
    {
        var first = GeneratorTestHelper.RunIncremental(Contracts);
        var second = GeneratorTestHelper.RunIncremental(Service, first.Driver);
        await Assert.That(first.Result.GeneratedSources.Any(s => s.HintName == "IOther.g.cs")).IsTrue();
        await Assert.That(second.Result.GeneratedSources.Any(s => s.HintName == "IOther.g.cs")).IsFalse();
        await Assert.That(second.Result.GeneratedSources.Any(s => s.HintName == "IService.g.cs")).IsTrue();
        await Assert.That(second.Result.Diagnostics.Length).IsEqualTo(0);
    }

    [Test]
    public async Task MovingInvalidMethodUpdatesDiagnosticAndReusesValidProxies()
    {
        const string source = Contracts + """

            [GenerateProxy]
            public interface IBad { System.Threading.Tasks.ValueTask Run(); }
            """;
        var first = GeneratorTestHelper.RunIncremental(source);
        var second = GeneratorTestHelper.RunIncremental("\n" + source, first.Driver);
        var originalLine = first.Result.Diagnostics.Single().Location.GetLineSpan().StartLinePosition.Line;
        var updated = second.Result.Diagnostics.Single();
        await Assert.That(updated.Id).IsEqualTo("PIPC001");
        await Assert.That(updated.Location.GetLineSpan().StartLinePosition.Line).IsEqualTo(originalLine + 1);
        await Assert.That(ProxyOutputs(second.Result).Count(r => r == IncrementalStepRunReason.Cached)).IsEqualTo(2);
    }

    [Test]
    public async Task ChangingReturnTypeSwitchesBetweenDiagnosticAndProxy()
    {
        const string source = """
            using PlainlyIpc.SourceGenerator;
            using System.Threading.Tasks;
            [GenerateProxy]
            public interface IService { ValueTask Run(); }
            """;

        var first = GeneratorTestHelper.RunIncremental(source);
        await GeneratorTestHelper.AssertDiagnostic(first.Result, "PIPC001", "Run");
        await Assert.That(first.Result.GeneratedSources.Any(s => s.HintName == "IService.g.cs")).IsFalse();

        var second = GeneratorTestHelper.RunIncremental(source.Replace("ValueTask", "Task", StringComparison.Ordinal), first.Driver);
        await Assert.That(second.Result.Diagnostics.Length).IsEqualTo(0);
        await Assert.That(second.Result.GeneratedSources.Any(s => s.HintName == "IService.g.cs")).IsTrue();

        var third = GeneratorTestHelper.RunIncremental(source, second.Driver);
        await GeneratorTestHelper.AssertDiagnostic(third.Result, "PIPC001", "Run");
        await Assert.That(third.Result.GeneratedSources.Any(s => s.HintName == "IService.g.cs")).IsFalse();
    }
}
