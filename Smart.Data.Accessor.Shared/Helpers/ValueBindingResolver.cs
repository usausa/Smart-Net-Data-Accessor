namespace Smart.Data.Accessor.Shared.Helpers;

using System.Collections.Immutable;
using System.Globalization;

using Microsoft.CodeAnalysis;

using SourceGenerateHelper;

internal static class ValueBindingResolver
{
    private const string DbTypeAttributeName = "Smart.Data.Accessor.Attributes.DbTypeAttribute";
    private const string DbTypeGenericAttributeName = "Smart.Data.Accessor.Attributes.DbTypeAttribute<TEnum>";
    private const string AnsiStringAttributeName = "Smart.Data.Accessor.Attributes.AnsiStringAttribute";
    private const string SqlSizeAttributeName = "Smart.Data.Accessor.Attributes.SqlSizeAttribute";

    public static ValueBindingInfo Resolve(
        ITypeSymbol valueType,
        ImmutableArray<AttributeData> attributes,
        in ValueBindingScope scope,
        bool isOutput,
        List<ValueBindingProblem> problems)
    {
        string? dbTypeExpression = null;
        int? size = null;
        ProviderDbTypeInfo? provider = null;
        var sawDbType = false;
        var sawGenericDbType = false;
        foreach (var attribute in attributes)
        {
            if (attribute.AttributeClass is not { } attributeClass)
            {
                continue;
            }

            if (attributeClass.IsGenericType)
            {
                if ((attributeClass.OriginalDefinition.ToDisplayString() != DbTypeGenericAttributeName) || (attribute.ConstructorArguments.Length == 0))
                {
                    continue;
                }

                sawGenericDbType = true;
                var enumType = attributeClass.TypeArguments[0];
                if ((attribute.ConstructorArguments[0].Value is { } value) &&
                    TryGetProviderDbType(enumType.ToDisplayString(), out var parameterTypeFullName, out var propertyName, out var isDbType))
                {
                    var rawValue = Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                    var enumName = enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    var valueExpression = rawValue.StartsWith("-", StringComparison.Ordinal) ? $"({enumName})({rawValue})" : $"({enumName}){rawValue}";
                    if (isDbType)
                    {
                        dbTypeExpression = valueExpression;
                    }
                    else
                    {
                        provider = new ProviderDbTypeInfo(parameterTypeFullName, propertyName, valueExpression);
                    }
                }
                else
                {
                    problems.Add(new ValueBindingProblem(ValueBindingProblemKind.ProviderDbTypeNotSupported, enumType.ToDisplayString()));
                }
                continue;
            }

            switch (attributeClass.ToDisplayString())
            {
                case DbTypeAttributeName when (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is int dbTypeValue):
                    sawDbType = true;
                    if (attribute.ConstructorArguments[0].IsDefinedEnumValue())
                    {
                        dbTypeExpression = $"(global::System.Data.DbType){dbTypeValue}";
                    }
                    else
                    {
                        problems.Add(new ValueBindingProblem(ValueBindingProblemKind.UndefinedDbType, EnumValueHelper.ToText(attribute.ConstructorArguments[0]), attribute));
                    }
                    break;
                case AnsiStringAttributeName:
                    dbTypeExpression ??= "global::System.Data.DbType.AnsiString";
                    break;
                case SqlSizeAttributeName when (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is int sizeValue):
                    size = sizeValue;
                    break;
            }
        }

        if (sawDbType && sawGenericDbType)
        {
            problems.Add(new ValueBindingProblem(ValueBindingProblemKind.DbTypeConflict, string.Empty));
        }

        var converter = ResolveConverter(valueType, attributes, scope.Method, scope.Container, scope.Profile, problems);
        if ((dbTypeExpression is null) && (provider is null) && (converter is null) &&
            MappingAttributeHelper.TryGetTypeMap(valueType, scope.TypeMaps, out var typeMap))
        {
            dbTypeExpression = typeMap.DbTypeExpression;
            size ??= typeMap.Size;
        }

        if (isOutput && (dbTypeExpression is null) && (provider is null))
        {
            dbTypeExpression = InferDbTypeExpression(converter?.DbType ?? valueType);
        }

        return new ValueBindingInfo(
            dbTypeExpression,
            size,
            converter is null ? valueType.GetEnumUnderlyingType()?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) : null,
            valueType is INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T },
            provider,
            converter is null
                ? null
                : new ConverterInfo(
                    converter.ConverterTypeFullName,
                    converter.DbType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    converter.ClrType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
    }

    public static bool HasDbTypeAttribute(ImmutableArray<AttributeData> attributes) =>
        attributes.Any(static x => IsDbTypeAttribute(x));

    public static bool IsDbTypeAttribute(AttributeData attribute) =>
        (attribute.AttributeClass is { } attributeClass) &&
        ((attributeClass.IsGenericType && (attributeClass.OriginalDefinition.ToDisplayString() == DbTypeGenericAttributeName)) ||
         (attributeClass.ToDisplayString() is DbTypeAttributeName or AnsiStringAttributeName));

    public static bool HasValueAttributes(ImmutableArray<AttributeData> attributes)
    {
        foreach (var attribute in attributes)
        {
            if (attribute.AttributeClass is not { } attributeClass)
            {
                continue;
            }

            if (IsDbTypeAttribute(attribute) ||
                (attributeClass.ToDisplayString() == SqlSizeAttributeName) ||
                ConverterScopeHelper.TryGetHandlerConverter(attribute, out _))
            {
                return true;
            }
        }
        return false;
    }

    public static (ValueBindingInfo Binding, ValueBindingInfo? ElementBinding) ResolveWithElement(
        ITypeSymbol valueType,
        ImmutableArray<AttributeData> attributes,
        in ValueBindingScope scope,
        bool isOutput,
        List<ValueBindingProblem> problems)
    {
        var valueProblems = new List<ValueBindingProblem>();
        var binding = Resolve(valueType, attributes, scope, isOutput, valueProblems);
        if (isOutput || (GetElementType(valueType) is not { } elementType))
        {
            problems.AddRange(valueProblems);
            return (binding, null);
        }

        var elementProblems = new List<ValueBindingProblem>();
        var elementBinding = Resolve(elementType, attributes, scope, false, elementProblems);
        foreach (var problem in valueProblems)
        {
            if ((problem.Kind != ValueBindingProblemKind.ConverterClrTypeMismatch) || elementProblems.Contains(problem))
            {
                problems.Add(problem);
            }
        }
        foreach (var problem in elementProblems)
        {
            if ((problem.Kind != ValueBindingProblemKind.ConverterClrTypeMismatch) && !valueProblems.Contains(problem))
            {
                problems.Add(problem);
            }
        }
        return (binding, elementBinding);
    }

    public static ConverterResolution? ResolveConverter(
        ITypeSymbol valueType,
        ImmutableArray<AttributeData> attributes,
        IMethodSymbol method,
        INamedTypeSymbol container,
        INamedTypeSymbol? profile,
        List<ValueBindingProblem> problems)
    {
        var memberConverters = ConverterScopeHelper.CollectHandlerConverters(attributes);
        if (memberConverters.Count > 0)
        {
            if (memberConverters.Count > 1)
            {
                problems.Add(new ValueBindingProblem(ValueBindingProblemKind.ConverterDuplicated, string.Empty));
            }

            return memberConverters[0] is { } explicitConverter
                ? Validate(explicitConverter, valueType, true, problems)
                : null;
        }

        var scopedConverter = ConverterScopeHelper.FindTypeKeyedConverter(method.GetAttributes(), valueType) ??
            ConverterScopeHelper.FindTypeKeyedConverter(container.GetAttributes(), valueType) ??
            (profile is null ? null : ConverterScopeHelper.FindTypeKeyedConverter(profile.GetAttributes(), valueType));
        return scopedConverter is null ? null : Validate(scopedConverter, valueType, false, problems);
    }

    public static ITypeSymbol? GetElementType(ITypeSymbol type) =>
        (type.SpecialType == SpecialType.System_String) || (type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Byte })
            ? null
            : type.GetCollectionElementType();

    private static ConverterResolution? Validate(INamedTypeSymbol converter, ITypeSymbol valueType, bool requireClrMatch, List<ValueBindingProblem> problems)
    {
        if (!ConverterScopeHelper.TryGetConverterTypes(converter, out var dbType, out var clrType))
        {
            problems.Add(new ValueBindingProblem(ValueBindingProblemKind.ConverterNotIValueConverter, converter.ToDisplayString()));
            return null;
        }

        if (!ConverterScopeHelper.ClrMatchesValueType(clrType, valueType))
        {
            if (requireClrMatch)
            {
                problems.Add(new ValueBindingProblem(ValueBindingProblemKind.ConverterClrTypeMismatch, string.Empty));
            }
            return null;
        }

        if (!ConverterScopeHelper.HasCallableConversionMethods(converter))
        {
            problems.Add(new ValueBindingProblem(ValueBindingProblemKind.ConverterMethodsMissing, converter.ToDisplayString()));
            return null;
        }

        return new ConverterResolution(converter.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), dbType, clrType);
    }

    private static bool TryGetProviderDbType(string enumFullName, out string parameterTypeFullName, out string propertyName, out bool isDbType)
    {
        isDbType = false;
        switch (enumFullName)
        {
            case "System.Data.DbType":
                parameterTypeFullName = "global::System.Data.Common.DbParameter";
                propertyName = "DbType";
                isDbType = true;
                return true;
            case "System.Data.SqlDbType":
                parameterTypeFullName = "global::Microsoft.Data.SqlClient.SqlParameter";
                propertyName = "SqlDbType";
                return true;
            case "MySql.Data.MySqlClient.MySqlDbType":
                parameterTypeFullName = "global::MySql.Data.MySqlClient.MySqlParameter";
                propertyName = "MySqlDbType";
                return true;
            case "MySqlConnector.MySqlDbType":
                parameterTypeFullName = "global::MySqlConnector.MySqlParameter";
                propertyName = "MySqlDbType";
                return true;
            case "NpgsqlTypes.NpgsqlDbType":
                parameterTypeFullName = "global::Npgsql.NpgsqlParameter";
                propertyName = "NpgsqlDbType";
                return true;
            case "Oracle.ManagedDataAccess.Client.OracleDbType":
                parameterTypeFullName = "global::Oracle.ManagedDataAccess.Client.OracleParameter";
                propertyName = "OracleDbType";
                return true;
            default:
                parameterTypeFullName = string.Empty;
                propertyName = string.Empty;
                return false;
        }
    }

    private static string? InferDbTypeExpression(ITypeSymbol type)
    {
        var resolvedType = ConverterScopeHelper.UnwrapNullable(type);
        if ((resolvedType.TypeKind == TypeKind.Enum) && (resolvedType is INamedTypeSymbol namedType) && (namedType.EnumUnderlyingType is { } underlyingType))
        {
            resolvedType = underlyingType;
        }
        return resolvedType.SpecialType switch
        {
            SpecialType.System_Boolean => "global::System.Data.DbType.Boolean",
            SpecialType.System_Byte => "global::System.Data.DbType.Byte",
            SpecialType.System_SByte => "global::System.Data.DbType.SByte",
            SpecialType.System_Int16 => "global::System.Data.DbType.Int16",
            SpecialType.System_UInt16 => "global::System.Data.DbType.UInt16",
            SpecialType.System_Int32 => "global::System.Data.DbType.Int32",
            SpecialType.System_UInt32 => "global::System.Data.DbType.UInt32",
            SpecialType.System_Int64 => "global::System.Data.DbType.Int64",
            SpecialType.System_UInt64 => "global::System.Data.DbType.UInt64",
            SpecialType.System_Single => "global::System.Data.DbType.Single",
            SpecialType.System_Double => "global::System.Data.DbType.Double",
            SpecialType.System_Decimal => "global::System.Data.DbType.Decimal",
            SpecialType.System_String => "global::System.Data.DbType.String",
            SpecialType.System_DateTime => "global::System.Data.DbType.DateTime",
            SpecialType.System_Char => "global::System.Data.DbType.StringFixedLength",
            _ when resolvedType is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Byte } => "global::System.Data.DbType.Binary",
            _ => resolvedType.ToDisplayString() switch
            {
                WellKnownTypeNames.Guid => "global::System.Data.DbType.Guid",
                WellKnownTypeNames.DateTimeOffset => "global::System.Data.DbType.DateTimeOffset",
                WellKnownTypeNames.TimeSpan => "global::System.Data.DbType.Time",
                _ => null
            }
        };
    }
}
