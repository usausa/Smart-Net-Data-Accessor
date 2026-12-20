namespace Smart.Data.Accessor.Shared.Helpers;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

// アクセサとクエリビルダーで共通する型ハンドラーの探索と、変換器の型・利用可否の判定を行う。
// Provides shared type-handler lookup and converter type and usability checks for both generators.
internal static class ConverterScopeHelper
{
    // ReSharper disable InconsistentNaming
    // ReSharper disable MemberCanBePrivate.Global
    public const string TypeHandlerGenericName = "Smart.Data.Accessor.Attributes.TypeHandlerAttribute<TConverter>";
    public const string TypeHandlerNonGenericName = "Smart.Data.Accessor.Attributes.TypeHandlerAttribute";
    public const string IValueConverterName = "Smart.Data.Accessor.Converters.IValueConverter<TDb, TClr>";
    // ReSharper restore MemberCanBePrivate.Global
    // ReSharper restore InconsistentNaming

    public static bool TryGetHandlerConverter(AttributeData attribute, out INamedTypeSymbol? converter)
    {
        for (var current = attribute.AttributeClass; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && (current.ConstructedFrom.ToDisplayString() == TypeHandlerGenericName))
            {
                converter = current.TypeArguments[0] as INamedTypeSymbol;
                return true;
            }
            if (current.ToDisplayString() == TypeHandlerNonGenericName)
            {
                converter = attribute.ConstructorArguments.Length > 0
                    ? attribute.ConstructorArguments[0].Value as INamedTypeSymbol
                    : null;
                return true;
            }
        }
        converter = null;
        return false;
    }

    public static List<INamedTypeSymbol?> CollectHandlerConverters(ImmutableArray<AttributeData> attributes)
    {
        var converters = new List<INamedTypeSymbol?>();
        foreach (var attribute in attributes)
        {
            if (TryGetHandlerConverter(attribute, out var converter))
            {
                converters.Add(converter);
            }
        }
        return converters;
    }

    public static INamedTypeSymbol? FindTypeKeyedConverter(ImmutableArray<AttributeData> attributes, ITypeSymbol valueType)
    {
        var underlying = UnwrapNullable(valueType);
        foreach (var converter in CollectHandlerConverters(attributes))
        {
            if ((converter is not null) &&
                TryGetConverterTypes(converter, out _, out var clrType) &&
                SymbolEqualityComparer.Default.Equals(clrType, underlying))
            {
                return converter;
            }
        }
        return null;
    }

    public static bool TryGetConverterTypes(INamedTypeSymbol converter, out ITypeSymbol dbType, out ITypeSymbol clrType)
    {
        var converterInterface = converter.AllInterfaces.FirstOrDefault(static x =>
            x.IsGenericType && (x.ConstructedFrom.ToDisplayString() == IValueConverterName));
        if (converterInterface is null)
        {
            dbType = null!;
            clrType = null!;
            return false;
        }
        dbType = converterInterface.TypeArguments[0];
        clrType = converterInterface.TypeArguments[1];
        return true;
    }

    public static ITypeSymbol UnwrapNullable(ITypeSymbol type) =>
        (type is INamedTypeSymbol namedTypeSymbol) && namedTypeSymbol.IsGenericType &&
        (namedTypeSymbol.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T)
            ? namedTypeSymbol.TypeArguments[0]
            : type;

    // 変換器の利用可否は共通で判定し、診断の報告は各ジェネレーターに委ねる。
    // Share converter usability checks while leaving diagnostic reporting to each generator.
    public static bool ClrMatchesValueType(ITypeSymbol clrType, ITypeSymbol valueType) =>
        SymbolEqualityComparer.Default.Equals(clrType, UnwrapNullable(valueType));

    public static bool HasCallableConversionMethods(INamedTypeSymbol converter) =>
        HasCallableStatic(converter, "FromDb") && HasCallableStatic(converter, "ToDb");

    private static bool HasCallableStatic(INamedTypeSymbol converter, string name) =>
        converter.GetMembers(name).OfType<IMethodSymbol>().Any(static x =>
            x.IsStatic &&
            (x.MethodKind == MethodKind.Ordinary) &&
            (x.DeclaredAccessibility == Accessibility.Public));
}
