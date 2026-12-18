using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Threading;

namespace PlainlyIpc.SourceGenerator;

[Generator(LanguageNames.CSharp)]
public sealed class ProxyClassCreator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor unsupportedValueTask = new(
        "PIPC001", "Unsupported RPC return type",
        "Method '{0}.{1}' returns an unsupported ValueTask. Use Task or Task<T> instead.",
        "PlainlyIpc", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private sealed record ProxyMethodDefinition(string Name, string ReturnType, IReadOnlyList<string> Generics,
        IReadOnlyList<(string Type, string Name, bool IsParams)> Parameters);

    private sealed record ProxyClassDefinition(string FullNamespace, string InterfaceNamespace, string InterfaceTypeName, string ClassName,
        string Accessibility, bool IsPartialClass, IReadOnlyList<ProxyMethodDefinition> Methods);

    private static readonly SymbolDisplayFormat fullyQualifiedFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | SymbolDisplayMiscellaneousOptions.UseSpecialTypes
        );

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(ctx =>
        {
            var source = """
                using System;

                namespace PlainlyIpc.SourceGenerator
                {
                    /// <summary>
                    /// Attribute for automatic generation of proxy classes.
                    /// </summary>
                    [AttributeUsage(AttributeTargets.Interface | AttributeTargets.Class)]
                    public sealed class GenerateProxyAttribute : Attribute
                    {
                    }
                }
                """;
            ctx.AddSource("GenerateProxyAttribute.g.cs", source);
        });

        var proxyTargets = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "PlainlyIpc.SourceGenerator.GenerateProxyAttribute",
                Predicate,
                Transform)
            .Where(static x => x is not null)
            .Select(static (x, _) => x!);

        context.RegisterSourceOutput(proxyTargets, Generate);
    }

    private static bool Predicate(SyntaxNode node, CancellationToken token)
    {
        _ = token;
        return node is TypeDeclarationSyntax typeDeclaration && typeDeclaration.AttributeLists.Count > 0;
    }

    private static ProxyClassDefinition? Transform(GeneratorAttributeSyntaxContext syntaxContext, CancellationToken token)
    {
        if (syntaxContext.TargetSymbol is not INamedTypeSymbol namedTypeSymbol) { return null; }
        if (namedTypeSymbol.IsStatic) { return null; }
        var isClass = namedTypeSymbol.TypeKind == TypeKind.Class;
        var isInterface = namedTypeSymbol.TypeKind == TypeKind.Interface;
        if (!isClass && !isInterface) { return null; }
        if (isClass && namedTypeSymbol.Interfaces.Length == 0) { return null; }

        var interfaceTypeSymbol = isClass ? namedTypeSymbol.Interfaces.First() : namedTypeSymbol;
        var fullNamespace = namedTypeSymbol.ContainingNamespace.IsGlobalNamespace ? string.Empty : namedTypeSymbol.ContainingNamespace.ToDisplayString();
        var interfaceNamespace = interfaceTypeSymbol.ContainingNamespace.IsGlobalNamespace ? string.Empty : interfaceTypeSymbol.ContainingNamespace.ToDisplayString();
        var interfaceTypeName = interfaceTypeSymbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        string className;
        if (isClass)
        {
            className = namedTypeSymbol.Name;
        }
        else
        {
            className = $"{interfaceTypeSymbol.Name}RemoteProxy";
            if (className.StartsWith("I", StringComparison.Ordinal))
            {
                className = className[1..];
            }
        }
        var accessibility = namedTypeSymbol.DeclaredAccessibility switch
        {
            Accessibility.NotApplicable => "private",
            Accessibility.Private => "private",
            Accessibility.ProtectedAndInternal => "protected",
            Accessibility.Protected => "protected",
            Accessibility.Internal => "internal",
            Accessibility.ProtectedOrInternal => "protected",
            Accessibility.Public => "public",
            _ => "private"
        };
        List<ProxyMethodDefinition> proxyMethods = [];
        var interfaces = interfaceTypeSymbol.AllInterfaces.Prepend(interfaceTypeSymbol);
        foreach (var methodSymbol in interfaces.SelectMany(type => type.GetMembers()).OfType<IMethodSymbol>())
        {
            if (methodSymbol.IsStatic || methodSymbol.DeclaredAccessibility != Accessibility.Public) { continue; }
            var returnType = GetFullTypeString(methodSymbol.ReturnType);
            var generics = methodSymbol.TypeArguments.Select(GetFullTypeString).ToArray();
            var parameters = methodSymbol.Parameters.Select(x => (Type: GetFullTypeString(x.Type), x.Name, x.IsParams)).ToArray();
            proxyMethods.Add(new(methodSymbol.Name, returnType, generics, parameters));
        }
        return new ProxyClassDefinition(fullNamespace, interfaceNamespace, interfaceTypeName, className, accessibility, isClass, proxyMethods);
    }

    private static void Generate(SourceProductionContext context, ProxyClassDefinition proxyTarget)
    {
        var builder = new RemoteProxyClassBuilder(proxyTarget.FullNamespace, proxyTarget.InterfaceNamespace,
            proxyTarget.InterfaceTypeName, proxyTarget.ClassName, proxyTarget.IsPartialClass, proxyTarget.Accessibility);
        foreach (var method in proxyTarget.Methods)
        {
            if (RemoteProxyClassBuilder.IsValueTask(method.ReturnType))
            {
                context.ReportDiagnostic(Diagnostic.Create(unsupportedValueTask, Location.None, proxyTarget.InterfaceTypeName, method.Name));
                return;
            }
            builder.AddRemoteCall(method.Name, method.ReturnType, method.Generics, method.Parameters);
        }
        context.AddSource(GetHintName(proxyTarget), builder.ToString());
    }

    private static string GetHintName(ProxyClassDefinition proxyTarget)
    {
        var prefix = string.IsNullOrWhiteSpace(proxyTarget.FullNamespace) ? proxyTarget.ClassName : $"{proxyTarget.FullNamespace}.{proxyTarget.ClassName}";
        return $"{prefix.Replace('<', '_').Replace('>', '_').Replace(',', '_').Replace(' ', '_')}.g.cs";
    }

    private static string GetFullTypeString(ISymbol symbol) => symbol.ToDisplayString(fullyQualifiedFormat);
}
