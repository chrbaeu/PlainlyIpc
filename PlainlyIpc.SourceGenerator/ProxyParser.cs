using Microsoft.CodeAnalysis;
using System.Threading;

namespace PlainlyIpc.SourceGenerator;

internal static class ProxyParser
{
    public static GenerationResult? Parse(GeneratorAttributeSyntaxContext context, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (context.TargetSymbol is not INamedTypeSymbol target) { return null; }
        var interfaceType = GetInterface(target);
        if (interfaceType is null) { return null; }

        var interfaceName = interfaceType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        List<Diagnostic> diagnostics = [];
        var methods = ParseMethods(interfaceType, interfaceName, context.TargetNode, diagnostics, token);
        if (diagnostics.Count > 0) { return new(null, diagnostics); }

        var proxy = new ProxyClassDefinition(
            target.GetNamespace(),
            interfaceType.GetNamespace(),
            interfaceName,
            GetProxyClassName(target),
            target.GetAccessibility(),
            target.TypeKind == TypeKind.Class,
            methods,
            target.GetHintName());
        return new(proxy, diagnostics);
    }

    private static INamedTypeSymbol? GetInterface(INamedTypeSymbol target) => target.TypeKind switch
    {
        TypeKind.Interface => target,
        TypeKind.Class when !target.IsStatic => target.Interfaces.FirstOrDefault(),
        _ => null
    };

    private static string GetProxyClassName(INamedTypeSymbol target)
    {
        if (target.TypeKind == TypeKind.Class) { return target.Name; }
        var name = $"{target.Name}RemoteProxy";
        return name.StartsWith("I", StringComparison.Ordinal) ? name[1..] : name;
    }

    private static List<ProxyMethodDefinition> ParseMethods(INamedTypeSymbol interfaceType, string interfaceName,
        SyntaxNode targetNode, List<Diagnostic> diagnostics, CancellationToken token)
    {
        List<ProxyMethodDefinition> methods = [];
        // Match RemoteCallExecutor: the wire format does not include declared parameter types.
        var groups = interfaceType.AllInterfaces.Prepend(interfaceType)
            .SelectMany(type => type.GetMembers()).OfType<IMethodSymbol>()
            .Where(method => !method.IsStatic && method.DeclaredAccessibility == Accessibility.Public)
            .GroupBy(method => (method.Name, method.Arity, method.Parameters.Length));

        foreach (var group in groups)
        {
            token.ThrowIfCancellationRequested();
            if (group.Count() > 1)
            {
                foreach (var method in group)
                {
                    Report(ProxyDiagnostics.AmbiguousRpcMethod, method);
                }
                continue;
            }

            var symbol = group.Single();
            var returnType = symbol.ReturnType.GetFullTypeString();
            if (RemoteProxyClassBuilder.IsValueTask(returnType))
            {
                Report(ProxyDiagnostics.UnsupportedValueTask, symbol);
                continue;
            }
            methods.Add(ParseMethod(symbol, returnType));
        }
        return methods;

        void Report(DiagnosticDescriptor descriptor, IMethodSymbol method)
        {
            var location = method.Locations.FirstOrDefault(l => l.IsInSource) ?? targetNode.GetLocation();
            diagnostics.Add(Diagnostic.Create(descriptor, location, interfaceName, method.Name));
        }
    }

    private static ProxyMethodDefinition ParseMethod(IMethodSymbol method, string returnType)
    {
        var generics = method.TypeArguments.Select(type => type.GetFullTypeString()).ToArray();
        var parameters = method.Parameters.Select(p =>
            (Type: p.Type.GetFullTypeString(), Name: SymbolExtensions.EscapeIdentifier(p.Name), p.IsParams)).ToArray();
        return new(SymbolExtensions.EscapeIdentifier(method.Name), returnType, generics, parameters);
    }
}
