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
        if (target.Arity > 0)
        {
            return new(null, [Diagnostic.Create(ProxyDiagnostics.UnsupportedGenericProxyTarget, location, target.Name)]);
        }
        var accessibility = ProxyValidator.GetProxyAccessibility(target);
        if (accessibility is null)
        {
            return new(null, [Diagnostic.Create(ProxyDiagnostics.UnsupportedProxyLocation, location, target.Name)]);
        }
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
        var symbols = ProxyValidator.ValidateMembers(target, interfaceType, interfaceName, location, diagnostics,
            context.SemanticModel.Compilation, token);
        if (diagnostics.Count > 0) { return new(null, diagnostics); }

        List<ProxyMethodDefinition> methods = [];
        foreach (var (symbol, isAsync, resultType) in symbols)
        {
            token.ThrowIfCancellationRequested();
            methods.Add(ParseMethod(symbol, isAsync, resultType, context.SemanticModel));
        }

        var proxy = new ProxyClassDefinition(
            target.GetNamespace(),
            interfaceType.GetFullTypeString(),
            GetProxyClassName(target),
            accessibility,
            target.TypeKind == TypeKind.Class,
            new(methods),
            target.GetHintName());
        return new(proxy, diagnostics);
    }

    private static string GetProxyClassName(INamedTypeSymbol target)
    {
        if (target.TypeKind == TypeKind.Class) { return target.Name; }
        var name = $"{target.Name}RemoteProxy";
        return name.StartsWith("I", StringComparison.Ordinal) ? name[1..] : name;
    }

    private static ProxyMethodDefinition ParseMethod(IMethodSymbol method, bool isAsync, ITypeSymbol? resultType, SemanticModel model)
    {
        var generics = method.TypeParameters.Select(type => SymbolExtensions.EscapeIdentifier(type.Name));
        var constraints = string.Concat(method.TypeParameters.Select(type => type.GetConstraints()));
        var parameters = method.Parameters.Select(p =>
            (Declaration: p.GetDeclaration(), Name: SymbolExtensions.EscapeIdentifier(p.Name)));
        var nullable = HasNullableAnnotations(method, model);
        return new(SymbolExtensions.EscapeIdentifier(method.Name), resultType?.GetFullTypeString() ?? "void",
            isAsync ? method.ReturnType.GetFullTypeString() : null, nullable, new(generics), constraints, new(parameters));
    }

    private static bool HasNullableAnnotations(IMethodSymbol method, SemanticModel model)
    {
        var location = method.Locations.FirstOrDefault(l => l.IsInSource);
        if (location?.SourceTree is { } tree)
        {
            if (tree != model.SyntaxTree) { model = model.Compilation.GetSemanticModel(tree); }
            return model.GetNullableContext(location.SourceSpan.Start).AnnotationsEnabled();
        }
        return method.ReturnNullableAnnotation != NullableAnnotation.None ||
            method.Parameters.Any(p => p.NullableAnnotation != NullableAnnotation.None) ||
            method.TypeParameters.Any(p => p.ReferenceTypeConstraintNullableAnnotation != NullableAnnotation.None);
    }
}
