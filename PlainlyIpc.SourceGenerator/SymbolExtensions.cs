using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace PlainlyIpc.SourceGenerator;

internal static class SymbolExtensions
{
    private static readonly SymbolDisplayFormat fullyQualifiedFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    public static string GetNamespace(this INamedTypeSymbol symbol) =>
        symbol.ContainingNamespace.IsGlobalNamespace ? string.Empty : symbol.ContainingNamespace.ToDisplayString();

    public static string GetFullTypeString(this ITypeSymbol symbol) => symbol.ToDisplayString(fullyQualifiedFormat);

    public static string GetAccessibility(this ISymbol symbol) => symbol.DeclaredAccessibility switch
    {
        Accessibility.Public => "public",
        Accessibility.Internal => "internal",
        Accessibility.ProtectedAndInternal or Accessibility.Protected or Accessibility.ProtectedOrInternal => "protected",
        _ => "private"
    };

    public static string EscapeIdentifier(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None
            ? "@" + name
            : name;

    public static string GetHintName(this INamedTypeSymbol target)
    {
        // Different source types can map to the same proxy class name.
        var name = target.MetadataName;
        for (var parent = target.ContainingType; parent is not null; parent = parent.ContainingType)
        {
            name = $"{parent.MetadataName}+{name}";
        }
        var fullNamespace = target.GetNamespace();
        if (fullNamespace.Length > 0) { name = $"{fullNamespace}.{name}"; }
        return $"{name.Replace('`', '-')}.g.cs";
    }
}
