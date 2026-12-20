namespace Smart.Data.Accessor.Shared.Helpers;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

// アクセサとクエリビルダーで共通する型マッピング属性とプロファイルを解決する。
// Resolves type-mapping attributes and profiles shared by accessor and query builder generators.
internal static class MappingAttributeHelper
{
    private const string TypeMapAttributeName = "Smart.Data.Accessor.Attributes.TypeMapAttribute";
    private const string DbTypeAttributeName = "Smart.Data.Accessor.Attributes.DbTypeAttribute";
    private const string ExecuteConfigAttributeName = "Smart.Data.Accessor.Attributes.ExecuteConfigAttribute";

    public static INamedTypeSymbol? ResolveProfile(INamedTypeSymbol container)
    {
        foreach (var attribute in container.GetAttributes())
        {
            if ((attribute.AttributeClass?.ToDisplayString() == ExecuteConfigAttributeName) &&
                (attribute.ConstructorArguments.Length >= 1) &&
                (attribute.ConstructorArguments[0].Value is INamedTypeSymbol profile))
            {
                return profile;
            }
        }
        return null;
    }

    public static Dictionary<string, TypeMapInfo> BuildTypeMapLookup(INamedTypeSymbol container, INamedTypeSymbol? profile)
    {
        // クラスの型マッピングをプロファイルの既定値より優先する。
        // Prefer class type mappings over profile defaults.
        var map = new Dictionary<string, TypeMapInfo>(StringComparer.Ordinal);
        CollectTypeMaps(container, map);
        if (profile is not null)
        {
            CollectTypeMaps(profile, map);
        }
        return map;
    }

    private static void CollectTypeMaps(INamedTypeSymbol owner, Dictionary<string, TypeMapInfo> map)
    {
        foreach (var attribute in owner.GetAttributes())
        {
            if ((attribute.AttributeClass?.ToDisplayString() != TypeMapAttributeName) ||
                (attribute.ConstructorArguments.Length < 2) ||
                (attribute.ConstructorArguments[0].Value is not ITypeSymbol clrType) ||
                (attribute.ConstructorArguments[1].Value is not int dbTypeValue) ||
                !EnumValueHelper.IsDefined(attribute.ConstructorArguments[1]))
            {
                continue;
            }

            var key = ConverterScopeHelper.UnwrapNullable(clrType).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (map.ContainsKey(key))
            {
                continue;
            }

            int? size = null;
            foreach (var namedArgument in attribute.NamedArguments)
            {
                if ((namedArgument.Key == "Size") && (namedArgument.Value.Value is int sizeValue))
                {
                    size = sizeValue;
                }
            }
            map[key] = new TypeMapInfo($"(global::System.Data.DbType){dbTypeValue}", size);
        }
    }

    public static List<(AttributeData Attribute, TypedConstant Value)> FindUndefinedTypeMaps(INamedTypeSymbol container, INamedTypeSymbol? profile)
    {
        var list = new List<(AttributeData Attribute, TypedConstant Value)>();
        CollectUndefinedTypeMaps(container, list);
        if (profile is not null)
        {
            CollectUndefinedTypeMaps(profile, list);
        }
        return list;
    }

    private static void CollectUndefinedTypeMaps(INamedTypeSymbol owner, List<(AttributeData Attribute, TypedConstant Value)> list)
    {
        foreach (var attribute in owner.GetAttributes())
        {
            if ((attribute.AttributeClass?.ToDisplayString() == TypeMapAttributeName) &&
                (attribute.ConstructorArguments.Length >= 2) &&
                !EnumValueHelper.IsDefined(attribute.ConstructorArguments[1]))
            {
                list.Add((attribute, attribute.ConstructorArguments[1]));
            }
        }
    }

    public static AttributeData? FindUndefinedDbType(ImmutableArray<AttributeData> attributes)
    {
        foreach (var attribute in attributes)
        {
            if ((attribute.AttributeClass?.ToDisplayString() == DbTypeAttributeName) &&
                (attribute.ConstructorArguments.Length > 0) &&
                !EnumValueHelper.IsDefined(attribute.ConstructorArguments[0]))
            {
                return attribute;
            }
        }
        return null;
    }

    public static bool TryGetTypeMap(ITypeSymbol type, Dictionary<string, TypeMapInfo> lookup, out TypeMapInfo info)
    {
        var key = ConverterScopeHelper.UnwrapNullable(type).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return lookup.TryGetValue(key, out info);
    }

    public static string? ResolvePropertyDbType(IPropertySymbol property) => ResolveDbType(property.GetAttributes());

    public static string? ResolveParameterDbType(IParameterSymbol parameter) => ResolveDbType(parameter.GetAttributes());

    private static string? ResolveDbType(ImmutableArray<AttributeData> attributes)
    {
        foreach (var attribute in attributes)
        {
            if ((attribute.AttributeClass?.ToDisplayString() == DbTypeAttributeName) &&
                (attribute.ConstructorArguments.Length > 0) &&
                (attribute.ConstructorArguments[0].Value is int dbTypeValue) &&
                EnumValueHelper.IsDefined(attribute.ConstructorArguments[0]))
            {
                return $"(global::System.Data.DbType){dbTypeValue}";
            }
        }
        return null;
    }
}

// 型マッピングの解決結果を保持する。
// Holds a resolved type mapping.
internal readonly record struct TypeMapInfo(string DbTypeExpression, int? Size);
