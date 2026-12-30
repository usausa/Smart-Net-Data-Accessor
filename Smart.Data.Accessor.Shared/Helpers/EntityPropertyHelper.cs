namespace Smart.Data.Accessor.Shared.Helpers;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using SourceGenerateHelper;

internal static class EntityPropertyHelper
{
    public static bool IsMapped(INamedTypeSymbol type, IPropertySymbol property, IAssemblySymbol assembly) =>
        type.TryGetRecordPrimaryConstructor(out var constructor)
            ? HasParameter(constructor, property.Name) || (!IsBasePrimaryConstructorProperty(type, property) && IsSettable(property, assembly))
            : IsSettable(property, assembly);

    // 基底レコードの位置引数のプロパティは、基底のコンストラクターが値を設定する。
    // The base constructor sets the properties of the positional parameters of a base record.
    public static bool IsBasePrimaryConstructorProperty(INamedTypeSymbol type, IPropertySymbol property)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.TryGetRecordPrimaryConstructor(out var constructor) && HasParameter(constructor, property.Name))
            {
                return true;
            }
        }
        return false;
    }

    public static bool HasParameter(IMethodSymbol method, string name) =>
        method.Parameters.Any(x => x.Name == name);

    public static bool TryGetRecordPrimaryConstructor(this INamedTypeSymbol entity, out IMethodSymbol primaryCtor)
    {
        primaryCtor = null!;
        if (!entity.IsRecord)
        {
            return false;
        }

        // 参照アセンブリの型には構文がないため、位置引数からコンパイラーが作る Deconstruct と引数が同じものを探す。
        // A type of a referenced assembly has no syntax: find the constructor whose parameters match the Deconstruct
        // method the compiler creates from the positional parameters.
        var deconstruct = entity.DeclaringSyntaxReferences.IsEmpty
            ? entity.GetMembers("Deconstruct").OfType<IMethodSymbol>().FirstOrDefault(static x => x.HasAttribute("System.Runtime.CompilerServices.CompilerGeneratedAttribute"))
            : null;
        foreach (var ctor in entity.InstanceConstructors)
        {
            if (ctor.Parameters.IsDefaultOrEmpty)
            {
                continue;
            }
            if ((deconstruct is not null) && HasSameParameters(ctor, deconstruct))
            {
                primaryCtor = ctor;
                return true;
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
        return false;
    }

    private static bool HasSameParameters(IMethodSymbol constructor, IMethodSymbol deconstruct)
    {
        if (constructor.Parameters.Length != deconstruct.Parameters.Length)
        {
            return false;
        }
        for (var i = 0; i < constructor.Parameters.Length; i++)
        {
            if ((constructor.Parameters[i].Name != deconstruct.Parameters[i].Name) ||
                !SymbolEqualityComparer.Default.Equals(constructor.Parameters[i].Type, deconstruct.Parameters[i].Type))
            {
                return false;
            }
        }
        return true;
    }

    // override したプロパティには、基底の属性も効く。同じ設定は派生側を優先する。
    // An overriding property also takes the attributes of the base property; its own setting wins over the same one of the base.
    public static ImmutableArray<AttributeData> GetColumnAttributes(this IPropertySymbol property)
    {
        var attributes = property.GetAttributes();
        return property.IsOverride && ValueBindingResolver.HasDbTypeAttribute(attributes)
            ? property.GetAttributes(true).RemoveAll(x => !attributes.Contains(x) && ValueBindingResolver.IsDbTypeAttribute(x))
            : property.GetAttributes(true);
    }

    public static bool IsSettable(IPropertySymbol property, IAssemblySymbol assembly) =>
        (property.DeclaredAccessibility == Accessibility.Public) &&
        !property.IsStatic &&
        (property.GetOwnOrInheritedSetMethod() is { } setter) &&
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
