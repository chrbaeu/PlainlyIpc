using Microsoft.CodeAnalysis;
using System.Threading;

namespace PlainlyIpc.SourceGenerator;

internal static class ProxyValidator
{
    public static List<IMethodSymbol> ValidateMembers(INamedTypeSymbol target, INamedTypeSymbol interfaceType,
        string interfaceName, Location fallback, List<Diagnostic> diagnostics, CancellationToken token)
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

        var byName = methods.ToLookup(m => m.Name);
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
            var returnType = symbol.ReturnType.GetFullTypeString();
            if (RemoteProxyClassBuilder.IsValueTask(returnType))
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
            if (!RemoteProxyClassBuilder.IsTask(returnType) && HasAsyncCollision(symbol, byName[symbol.Name + "Async"], target))
            {
                Report(ProxyDiagnostics.AsyncMethodCollision, symbol, symbol.Name);
            }
        }
        return methods;

        void Report(DiagnosticDescriptor descriptor, ISymbol member, params object[] arguments)
        {
            var location = member.Locations.FirstOrDefault(l => l.IsInSource) ?? fallback;
            diagnostics.Add(Diagnostic.Create(descriptor, location, arguments));
        }
    }

    private static bool IsUnsupportedType(ITypeSymbol type) =>
        type.IsRefLikeType || type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer ||
        type is IArrayTypeSymbol array && IsUnsupportedType(array.ElementType);

    private static bool HasAsyncCollision(IMethodSymbol method, IEnumerable<IMethodSymbol> candidates, INamedTypeSymbol target)
    {
        if (target.TypeKind == TypeKind.Class)
        {
            candidates = candidates.Concat(target.GetMembers(method.Name + "Async").OfType<IMethodSymbol>());
        }
        foreach (var candidate in candidates)
        {
            if (candidate.Arity != method.Arity || candidate.Parameters.Length != method.Parameters.Length ||
                candidate.Parameters.Any(p => p.RefKind != RefKind.None)) { continue; }

            // Compare generic methods using the same type parameters, regardless of their names.
            var other = candidate.IsGenericMethod ? candidate.Construct(method.TypeArguments.ToArray()) : candidate;
            if (method.Parameters.Select(p => p.Type).SequenceEqual(
                other.Parameters.Select(p => p.Type), SymbolEqualityComparer.Default)) { return true; }
        }
        return false;
    }
}
