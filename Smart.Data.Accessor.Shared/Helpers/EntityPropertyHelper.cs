namespace Smart.Data.Accessor.Shared.Helpers;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using SourceGenerateHelper;

internal static class EntityPropertyHelper
{
    public static bool IsMapped(INamedTypeSymbol type, IPropertySymbol property, IAssemblySymbol assembly) =>
        type.IsRecord && type.TryGetRecordPrimaryConstructor(out var constructor)
            ? constructor.Parameters.Any(x => x.Name == property.Name)
            : IsSettable(property, assembly);

    public static bool TryGetRecordPrimaryConstructor(this INamedTypeSymbol entity, out IMethodSymbol primaryCtor)
    {
        foreach (var ctor in entity.InstanceConstructors)
        {
            if (ctor.Parameters.IsDefaultOrEmpty)
            {
                continue;
            }
            foreach (var declRef in ctor.DeclaringSyntaxReferences)
            {
                if (declRef.GetSyntax() is RecordDeclarationSyntax)
                {
                    primaryCtor = ctor;
                    return true;
                }
            }
        }
        primaryCtor = null!;
        return false;
    }

    public static bool IsSettable(IPropertySymbol property, IAssemblySymbol assembly) =>
        (property.DeclaredAccessibility == Accessibility.Public) &&
        !property.IsStatic &&
        (property.SetMethod is { } setter) &&
        IsWritable(setter, assembly) &&
        !IsObsoleteError(property);

    private static bool IsWritable(IMethodSymbol setter, IAssemblySymbol assembly) =>
        setter.DeclaredAccessibility switch
        {
            Accessibility.Public => true,
            Accessibility.Internal or Accessibility.ProtectedOrInternal => setter.ContainingAssembly.GivesAccessTo(assembly),
            _ => false
        };

    public static bool IsObsoleteError(ISymbol symbol) =>
        symbol.IsObsolete(out var isError) && isError;
}
