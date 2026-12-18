using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Globalization;

namespace PlainlyIpc.SourceGenerator;

internal static class SymbolExtensions
{
    private static readonly SymbolDisplayFormat fullyQualifiedFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | SymbolDisplayMiscellaneousOptions.UseSpecialTypes |
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly SymbolDisplayFormat parameterFormat = fullyQualifiedFormat.WithParameterOptions(
        SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName |
        SymbolDisplayParameterOptions.IncludeParamsRefOut);

    public static string GetDeclaration(this IParameterSymbol parameter)
    {
        var declaration = parameter.ToDisplayString(parameterFormat);
        return parameter.HasExplicitDefaultValue
            ? $"{declaration} = {FormatDefault(parameter.Type, parameter.ExplicitDefaultValue)}"
            : declaration;
    }

    private static string FormatDefault(ITypeSymbol type, object? value)
    {
        if (value is null) { return type.IsReferenceType ? "null" : "default"; }
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
        }
        var literal = value switch
        {
            float n when float.IsNaN(n) => "float.NaN",
            float n when float.IsInfinity(n) => n > 0 ? "float.PositiveInfinity" : "float.NegativeInfinity",
            float n => n.ToString("R", CultureInfo.InvariantCulture) + "F",
            double n when double.IsNaN(n) => "double.NaN",
            double n when double.IsInfinity(n) => n > 0 ? "double.PositiveInfinity" : "double.NegativeInfinity",
            double n => n.ToString("R", CultureInfo.InvariantCulture) + "D",
            decimal n => n.ToString(CultureInfo.InvariantCulture) + "M",
            _ => SymbolDisplay.FormatPrimitive(value, quoteStrings: true, useHexadecimalNumbers: false) ?? "default"
        };
        return type.TypeKind == TypeKind.Enum ? $"({type.GetFullTypeString()})({literal})" : literal;
    }

    public static string GetConstraints(this ITypeParameterSymbol parameter)
    {
        List<string> constraints = [];
        if (parameter.HasUnmanagedTypeConstraint) { constraints.Add("unmanaged"); }
        else if (parameter.HasValueTypeConstraint) { constraints.Add("struct"); }
        else if (parameter.HasReferenceTypeConstraint)
        {
            constraints.Add(parameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated ? "class?" : "class");
        }
        else if (parameter.HasNotNullConstraint) { constraints.Add("notnull"); }

        foreach (var type in parameter.ConstraintTypes) { constraints.Add(type.GetFullTypeString()); }
        if (parameter.HasConstructorConstraint) { constraints.Add("new()"); }
        return constraints.Count == 0 ? "" : $" where {EscapeIdentifier(parameter.Name)} : {string.Join(", ", constraints)}";
    }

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
