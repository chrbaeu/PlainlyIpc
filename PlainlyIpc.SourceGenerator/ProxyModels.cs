using Microsoft.CodeAnalysis;

namespace PlainlyIpc.SourceGenerator;

internal sealed record ProxyMethodDefinition(
    string Name,
    string ResultType,
    string? AsyncReturnType,
    bool NullableEnabled,
    EquatableArray<string> Generics,
    string Constraints,
    EquatableArray<(string Declaration, string Name)> Parameters);

internal sealed record ProxyClassDefinition(
    string FullNamespace,
    string InterfaceTypeName,
    string ClassName,
    string Accessibility,
    bool IsPartialClass,
    EquatableArray<ProxyMethodDefinition> Methods,
    string HintName);

internal sealed record GenerationResult(ProxyClassDefinition? Proxy, IReadOnlyList<Diagnostic> Diagnostics);
