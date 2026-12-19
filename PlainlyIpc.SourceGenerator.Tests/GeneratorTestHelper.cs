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
        options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true,
            generalDiagnosticOption: ReportDiagnostic.Error));

    public static GeneratorRunResult Run(string source, string? partialSource = null, string? expectedCompilerError = null)
        => Compile(source, null, partialSource, expectedCompilerError).Result;

    public static async Task<INamedTypeSymbol> AssertGenerated(string source, string hintName, string typeName)
    {
        var (_, result, output) = Compile(source);
        await Assert.That(result.Diagnostics.Length).IsEqualTo(0);
        var generated = result.GeneratedSources.Single(s => s.HintName == hintName);
        var type = output.GetTypeByMetadataName(typeName)
            ?? throw new InvalidOperationException($"Missing generated type {typeName}.");
        await Assert.That(type.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == generated.SyntaxTree)).IsTrue();
        return type;
    }

    public static async Task AssertDiagnostic(GeneratorRunResult result, string id, string? identifier = null)
    {
        var diagnostic = result.Diagnostics.Single();
        await Assert.That(diagnostic.Id).IsEqualTo(id);
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        var location = diagnostic.Location;
        await Assert.That(location.IsInSource).IsTrue();
        if (identifier is not null)
        {
            var text = await location.SourceTree!.GetTextAsync();
            await Assert.That(text.ToString(location.SourceSpan)).IsEqualTo(identifier);
        }
    }

    public static (GeneratorDriver Driver, GeneratorRunResult Result) RunIncremental(string source, GeneratorDriver? driver = null)
    {
        driver ??= CSharpGeneratorDriver.Create(
            generators: [new ProxyClassCreator().AsSourceGenerator()],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        var (updated, result, _) = Compile(source, driver);
        return (updated, result);
    }

    private static (GeneratorDriver Driver, GeneratorRunResult Result, Compilation Output) Compile(
        string source, GeneratorDriver? driver = null, string? partialSource = null, string? expectedCompilerError = null)
    {
        var input = BaseCompilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, path: "Contracts.cs"));
        if (partialSource is not null)
        {
            input = input.AddSyntaxTrees(CSharpSyntaxTree.ParseText(partialSource, path: "Proxy.cs"));
        }
        driver ??= CSharpGeneratorDriver.Create(new ProxyClassCreator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out _);
        var result = driver.GetRunResult().Results.Single();
        if (result.Exception is not null)
        {
            throw new InvalidOperationException("Proxy generation failed.", result.Exception);
        }

        // Check the contract and generated files together. Tests assert generator diagnostics separately.
        var errors = output.GetDiagnostics().Where(d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning).ToArray();
        if (expectedCompilerError is not null)
        {
            // A rejected partial proxy may leave its interface unimplemented in the input file.
            if (errors.Length != 1 || errors[0].Id != expectedCompilerError || errors[0].Location.SourceTree != input.SyntaxTrees.First())
            {
                throw new InvalidOperationException($"Expected only {expectedCompilerError} in Contracts.cs. Got: {string.Join("; ", errors.AsEnumerable())}");
            }
        }
        else if (errors.Length > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
        }
        return (driver, result, output);
    }
}
