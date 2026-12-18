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

    public static readonly DiagnosticDescriptor UnsupportedParameter = new(
        "PIPC003", "Unsupported RPC parameter",
        "Parameter '{0}' cannot be passed by RPC. Use a by-value parameter without pointers or ref-like types.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedMember = new(
        "PIPC004", "Unsupported RPC member",
        "RPC proxies do not support member '{0}'. Use an instance method instead.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidProxyClass = new(
        "PIPC005", "Invalid proxy class",
        "Proxy class '{0}' must be a non-static partial class",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidProxyInterface = new(
        "PIPC006", "Invalid proxy interface selection",
        "Proxy class '{0}' must directly implement exactly one interface",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AsyncMethodCollision = new(
        "PIPC007", "Conflicting asynchronous proxy method",
        "The generated method '{0}Async' conflicts with an existing method of the same signature. Rename one of the methods.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedReturnType = new(
        "PIPC008", "Unsupported RPC return type",
        "Method '{0}' cannot return by reference or return a pointer or ref-like type over RPC",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedGenericProxyTarget = new(
        "PIPC009", "Unsupported generic proxy target",
        "Proxy target '{0}' cannot be generic. Use a non-generic partial class implementing a closed interface instead.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ProxyFieldCollision = new(
        "PIPC010", "Proxy field collision",
        "Member '{0}' conflicts with the generated proxy field 'ipcHandler'",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ProxyConstructorCollision = new(
        "PIPC011", "Proxy constructor collision",
        "Proxy '{0}' already declares a constructor with a single IIpcHandler parameter",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ProxyMethodCollision = new(
        "PIPC012", "Proxy method collision",
        "Member '{0}' conflicts with a generated proxy method of the same name",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedProxyLocation = new(
        "PIPC013", "Unsupported proxy declaration",
        "Cannot generate a top-level proxy for '{0}'. Use a top-level partial class or an accessible interface outside generic types.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);
}
