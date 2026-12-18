using Microsoft.CodeAnalysis;

namespace PlainlyIpc.SourceGenerator.Tests;

internal sealed class ProxyIncrementalTests
{
    private const string Contracts = """
        using PlainlyIpc.SourceGenerator;
        [GenerateProxy]
        public interface IService { int Read(int id); void Save(); }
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
        var first = GeneratorTestHelper.Run(WithUnrelatedClass, GeneratorTestHelper.CreateDriver());
        var second = GeneratorTestHelper.Run(source, first.Driver);

        var outputs = ProxyOutputs(second.Result);
        await Assert.That(outputs.Length).IsEqualTo(2);
        foreach (var reason in outputs)
        {
            await Assert.That(reason).IsEqualTo(IncrementalStepRunReason.Cached);
        }
    }

    [Test]
    [Arguments("int Read(int key); void Save();")]
    [Arguments("int Read(string id); void Save();")]
    [Arguments("long Read(int id); void Save();")]
    [Arguments("int Read(int id); void Save(); void Reset();")]
    [Arguments("int Read(int id);")]
    public async Task RegeneratesOnlyChangedProxy(string methods)
    {
        var first = GeneratorTestHelper.Run(Contracts, GeneratorTestHelper.CreateDriver());
        var source = Contracts.Replace("int Read(int id); void Save();", methods);
        var second = GeneratorTestHelper.Run(source, first.Driver);

        var outputs = ProxyOutputs(second.Result);
        await Assert.That(outputs.Length).IsEqualTo(2);
        await Assert.That(outputs[0]).IsEqualTo(IncrementalStepRunReason.Modified);
        await Assert.That(outputs[1]).IsEqualTo(IncrementalStepRunReason.Cached);
    }

    [Test]
    [Arguments("int Get(int n = 1);", "int Get(int n = 2);")]
    [Arguments("string Get();", "string? Get();")]
    [Arguments("T Get<T>() where T : class;", "T Get<T>() where T : class, new();")]
    public async Task SignatureChangesInvalidateCachedProxy(string before, string after)
    {
        var source = "#nullable enable\n" + Contracts.Replace("int Read(int id); void Save();", before);
        var first = GeneratorTestHelper.Run(source, GeneratorTestHelper.CreateDriver());
        var second = GeneratorTestHelper.Run(source.Replace(before, after), first.Driver);
        await Assert.That(ProxyOutputs(second.Result)[0]).IsEqualTo(IncrementalStepRunReason.Modified);
        await Assert.That(ProxyOutputs(second.Result)[1]).IsEqualTo(IncrementalStepRunReason.Cached);
    }

    [Test]
    public async Task MovingInvalidMethodUpdatesDiagnosticAndReusesValidProxies()
    {
        const string source = Contracts + """

            [GenerateProxy]
            public interface IBad { System.Threading.Tasks.ValueTask Run(); }
            """;
        var first = GeneratorTestHelper.Run(source, GeneratorTestHelper.CreateDriver());
        var second = GeneratorTestHelper.Run("\n" + source, first.Driver);
        var originalLine = first.Result.Diagnostics.Single().Location.GetLineSpan().StartLinePosition.Line;
        var updated = second.Result.Diagnostics.Single();
        await Assert.That(updated.Id).IsEqualTo("PIPC001");
        await Assert.That(updated.Location.GetLineSpan().StartLinePosition.Line).IsEqualTo(originalLine + 1);
        await Assert.That(ProxyOutputs(second.Result).Count(r => r == IncrementalStepRunReason.Cached)).IsEqualTo(2);
    }

    [Test]
    public async Task CorrectingReturnTypeRemovesDiagnosticAndGeneratesProxy()
    {
        const string source = """
            using PlainlyIpc.SourceGenerator;
            using System.Threading.Tasks;
            [GenerateProxy]
            public interface IService { ValueTask Run(); }
            """;

        var first = GeneratorTestHelper.Run(source, GeneratorTestHelper.CreateDriver());
        await Assert.That(first.Result.Diagnostics.Single().Id).IsEqualTo("PIPC001");
        await Assert.That(first.Result.GeneratedSources.Any(s => s.HintName == "IService.g.cs")).IsFalse();

        var second = GeneratorTestHelper.Run(source.Replace("ValueTask", "Task"), first.Driver);
        await Assert.That(second.Result.Diagnostics.Length).IsEqualTo(0);
        await Assert.That(second.Result.GeneratedSources.Any(s => s.HintName == "IService.g.cs")).IsTrue();
    }
}
