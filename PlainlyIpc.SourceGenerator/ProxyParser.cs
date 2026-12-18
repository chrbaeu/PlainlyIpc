using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Threading;

namespace PlainlyIpc.SourceGenerator;

internal static class ProxyParser
{
    public static GenerationResult? Parse(GeneratorAttributeSyntaxContext context, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (context.TargetSymbol is not INamedTypeSymbol target) { return null; }
        if (context.TargetNode is not TypeDeclarationSyntax declaration) { return null; }
        var location = declaration.Identifier.GetLocation();
        var interfaceType = target;
        if (target.TypeKind == TypeKind.Class)
        {
            if (target.IsStatic || !declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                return new(null, [Diagnostic.Create(ProxyDiagnostics.InvalidProxyClass, location, target.Name)]);
            }
            if (target.Interfaces.Length != 1)
            {
                return new(null, [Diagnostic.Create(ProxyDiagnostics.InvalidProxyInterface, location, target.Name)]);
            }
            interfaceType = target.Interfaces[0];
        }
        else if (target.TypeKind != TypeKind.Interface) { return null; }

        var interfaceName = interfaceType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        List<Diagnostic> diagnostics = [];
        var symbols = ProxyValidator.ValidateMembers(target, interfaceType, interfaceName, location, diagnostics, token);
        if (diagnostics.Count > 0) { return new(null, diagnostics); }

        List<ProxyMethodDefinition> methods = [];
        foreach (var symbol in symbols)
        {
            token.ThrowIfCancellationRequested();
            methods.Add(ParseMethod(symbol));
        }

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

    private static string GetProxyClassName(INamedTypeSymbol target)
    {
        if (target.TypeKind == TypeKind.Class) { return target.Name; }
        var name = $"{target.Name}RemoteProxy";
        return name.StartsWith("I", StringComparison.Ordinal) ? name[1..] : name;
    }

    private static ProxyMethodDefinition ParseMethod(IMethodSymbol method)
    {
        var returnType = method.ReturnType.GetFullTypeString();
        var generics = method.TypeArguments.Select(type => type.GetFullTypeString()).ToArray();
        var parameters = method.Parameters.Select(p =>
            (Type: p.Type.GetFullTypeString(), Name: SymbolExtensions.EscapeIdentifier(p.Name), p.IsParams)).ToArray();
        return new(SymbolExtensions.EscapeIdentifier(method.Name), returnType, generics, parameters);
    }
}
