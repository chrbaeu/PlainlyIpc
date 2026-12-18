namespace PlainlyIpc.SourceGenerator.Tests;

internal sealed class ProxyIncrementalTests
{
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
