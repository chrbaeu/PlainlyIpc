using Microsoft.CodeAnalysis;
using System.Threading;

namespace PlainlyIpc.SourceGenerator;

internal static class ProxyValidator
{
    public static string? GetProxyAccessibility(INamedTypeSymbol target)
    {
        if (target.TypeKind == TypeKind.Class && target.ContainingType is not null) { return null; }
        var accessibility = "public";
        for (var type = target; type is not null; type = type.ContainingType)
        {
            if (type.IsFileLocal || type.Arity > 0) { return null; }
            if (type.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal)
            {
                accessibility = "internal";
            }
            else if (type.DeclaredAccessibility != Accessibility.Public) { return null; }
        }
        return accessibility;
    }

    public static List<(IMethodSymbol Method, bool IsAsync, ITypeSymbol? ResultType)> ValidateMembers(
        INamedTypeSymbol target, INamedTypeSymbol interfaceType, string interfaceName, Location fallback,
        List<Diagnostic> diagnostics, Compilation compilation, CancellationToken token)
    {
        List<IMethodSymbol> methods = [];
        foreach (var member in interfaceType.AllInterfaces.Prepend(interfaceType).SelectMany(type => type.GetMembers()))
        {
            token.ThrowIfCancellationRequested();
            if (member.DeclaredAccessibility != Accessibility.Public || (member.IsStatic && !member.IsAbstract)) { continue; }
            if (member is IMethodSymbol { IsStatic: false, MethodKind: MethodKind.Ordinary } method)
            {
                methods.Add(method);
            }
            else if (member is IPropertySymbol or IEventSymbol or IMethodSymbol { IsStatic: true, AssociatedSymbol: null })
            {
                Report(ProxyDiagnostics.UnsupportedMember, member, member.Name);
            }
        }

        if (target.TypeKind == TypeKind.Class)
        {
            foreach (var member in target.GetMembers("ipcHandler"))
            {
                Report(ProxyDiagnostics.ProxyFieldCollision, member, member.Name);
            }
            var handler = compilation.GetTypeByMetadataName("PlainlyIpc.Interfaces.IIpcHandler");
            foreach (var constructor in target.InstanceConstructors)
            {
                if (constructor.Parameters is [{ RefKind: RefKind.None } parameter] &&
                    SymbolEqualityComparer.Default.Equals(parameter.Type, handler))
                {
                    Report(ProxyDiagnostics.ProxyConstructorCollision, constructor, target.Name);
                }
            }
        }

        var byName = methods.ToLookup(m => m.Name);
        var task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
        var genericTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
        var valueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask");
        var genericValueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
        List<(IMethodSymbol, bool, ITypeSymbol?)> validated = [];
        // Match RemoteCallExecutor: the wire format does not include declared parameter types.
        foreach (var group in methods.GroupBy(m => (m.Name, m.Arity, m.Parameters.Length)))
        {
            token.ThrowIfCancellationRequested();
            if (group.Count() > 1)
            {
                foreach (var method in group)
                {
                    Report(ProxyDiagnostics.AmbiguousRpcMethod, method, interfaceName, method.Name);
                }
                continue;
            }

            var symbol = group.Single();
            var definition = symbol.ReturnType.OriginalDefinition;
            bool Matches(INamedTypeSymbol? type) => SymbolEqualityComparer.Default.Equals(definition, type);
            if (Matches(valueTask) || Matches(genericValueTask))
            {
                Report(ProxyDiagnostics.UnsupportedValueTask, symbol, interfaceName, symbol.Name);
            }
            if (symbol.RefKind != RefKind.None || IsUnsupportedType(symbol.ReturnType))
            {
                Report(ProxyDiagnostics.UnsupportedReturnType, symbol, symbol.Name);
            }
            foreach (var parameter in symbol.Parameters)
            {
                if (parameter.RefKind != RefKind.None || IsUnsupportedType(parameter.Type))
                {
                    Report(ProxyDiagnostics.UnsupportedParameter, parameter, parameter.Name);
                }
            }
            var isTask = Matches(task);
            var isGenericTask = Matches(genericTask);
            if (symbol.Name == "ipcHandler")
            {
                Report(ProxyDiagnostics.ProxyFieldCollision, symbol, symbol.Name);
            }
            if (target.TypeKind == TypeKind.Class)
            {
                if (symbol.Name == target.Name)
                {
                    Report(ProxyDiagnostics.ProxyMethodCollision, target, target.Name);
                }
                foreach (var member in target.GetMembers(symbol.Name))
                {
                    if (ConflictsWithMethod(symbol, member))
                    {
                        Report(ProxyDiagnostics.ProxyMethodCollision, member, member.Name);
                    }
                }
            }
            if (!isTask && !isGenericTask && HasAsyncCollision(symbol, byName[symbol.Name + "Async"], target))
            {
                Report(ProxyDiagnostics.AsyncMethodCollision, symbol, symbol.Name);
            }
            validated.Add((symbol, isTask || isGenericTask, isTask ? null :
                isGenericTask ? ((INamedTypeSymbol)symbol.ReturnType).TypeArguments[0] : symbol.ReturnType));
        }
        return validated;

        void Report(DiagnosticDescriptor descriptor, ISymbol member, params object[] arguments)
        {
            var location = member.Locations.FirstOrDefault(l => l.IsInSource) ?? fallback;
            diagnostics.Add(Diagnostic.Create(descriptor, location, arguments));
        }
    }

    private static bool IsUnsupportedType(ITypeSymbol type) =>
        type.IsRefLikeType || type is ITypeParameterSymbol { AllowsRefLikeType: true } ||
        type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer ||
        type is IArrayTypeSymbol array && IsUnsupportedType(array.ElementType);

    private static bool HasAsyncCollision(IMethodSymbol method, IEnumerable<IMethodSymbol> candidates, INamedTypeSymbol target)
    {
        if (target.TypeKind == TypeKind.Class)
        {
            if (target.Name == method.Name + "Async") { return true; }
            if (target.GetMembers(method.Name + "Async").Any(member => ConflictsWithMethod(method, member))) { return true; }
        }
        return candidates.Any(candidate => ConflictsWithMethod(method, candidate));
    }

    private static bool ConflictsWithMethod(IMethodSymbol method, ISymbol member)
    {
        if (member is not IMethodSymbol candidate) { return true; }
        if (candidate.Arity != method.Arity || candidate.Parameters.Length != method.Parameters.Length ||
            candidate.Parameters.Any(p => p.RefKind != RefKind.None)) { return false; }

        // Compare generic methods using the same type parameters, regardless of their names.
        var other = candidate.IsGenericMethod ? candidate.Construct(method.TypeArguments.ToArray()) : candidate;
        return method.Parameters.Select(p => p.Type).SequenceEqual(
            other.Parameters.Select(p => p.Type), SymbolEqualityComparer.Default);
    }
}
