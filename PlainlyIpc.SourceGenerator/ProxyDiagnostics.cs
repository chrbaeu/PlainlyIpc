using Microsoft.CodeAnalysis;

namespace PlainlyIpc.SourceGenerator;

internal static class ProxyDiagnostics
{
    private const string Category = "PlainlyIpc";

    public static readonly DiagnosticDescriptor UnsupportedValueTask = new(
        "PIPC001", "Unsupported RPC return type",
        "Method '{0}.{1}' returns an unsupported ValueTask. Use Task or Task<T> instead.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AmbiguousRpcMethod = new(
        "PIPC002", "Ambiguous RPC overload",
        "RPC cannot distinguish overloads of '{0}.{1}' with the same number of parameters and generic arguments. Rename one of the methods.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);
}
