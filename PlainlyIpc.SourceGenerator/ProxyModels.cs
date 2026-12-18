using Microsoft.CodeAnalysis;

namespace PlainlyIpc.SourceGenerator;

internal sealed record ProxyMethodDefinition(
    string Name,
    string ReturnType,
    EquatableArray<string> Generics,
    EquatableArray<(string Type, string Name, bool IsParams)> Parameters);

internal sealed record ProxyClassDefinition(
    string FullNamespace,
    string InterfaceNamespace,
    string InterfaceTypeName,
    string ClassName,
    string Accessibility,
    bool IsPartialClass,
    EquatableArray<ProxyMethodDefinition> Methods,
    string HintName);

internal sealed record GenerationResult(ProxyClassDefinition? Proxy, IReadOnlyList<Diagnostic> Diagnostics);
