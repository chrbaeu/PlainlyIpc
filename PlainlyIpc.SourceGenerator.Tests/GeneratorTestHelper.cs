using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using PlainlyIpc.Interfaces;

namespace PlainlyIpc.SourceGenerator.Tests;

internal static class GeneratorTestHelper
{
    private static readonly CSharpCompilation BaseCompilation = CSharpCompilation.Create(
        "TestContracts",
        references: new[]
        {
            typeof(object).Assembly.Location,
            Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll"),
            typeof(System.Linq.Expressions.Expression).Assembly.Location,
            typeof(IIpcHandler).Assembly.Location
        }.Select(path => MetadataReference.CreateFromFile(path)),
        options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

    public static GeneratorDriver CreateDriver() =>
        CSharpGeneratorDriver.Create(
            generators: [new ProxyClassCreator().AsSourceGenerator()],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    public static GeneratorRunResult Run(string source) => Run(source, CreateDriver()).Result;

    public static (GeneratorDriver Driver, GeneratorRunResult Result) Run(string source, GeneratorDriver driver)
    {
        var input = BaseCompilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, path: "Contracts.cs"));
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out _);
        var result = driver.GetRunResult().Results.Single();
        if (result.Exception is not null)
        {
            throw new InvalidOperationException("Proxy generation failed.", result.Exception);
        }

        // Generator diagnostics are checked by the tests. The resulting C# must always compile.
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
        }
        return (driver, result);
    }
}
