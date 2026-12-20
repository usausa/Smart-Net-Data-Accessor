namespace Smart.Data.Accessor.Shared.Builders;

using Microsoft.CodeAnalysis;

using Smart.Data.Accessor.Shared.Helpers;

using SourceGenerateHelper;

// クエリビルダーが共通して使うテーブル名、引数、エンティティ列とその束縛情報を解決する。
// Resolves table names, arguments, entity columns, and binding metadata shared by query builders.
internal static class MethodResolver
{
    private const string NameAttributeName = "Smart.Data.Accessor.Attributes.NameAttribute";
    private const string LimitAttributeName = "Smart.Data.Accessor.Attributes.LimitAttribute";
    private const string OffsetAttributeName = "Smart.Data.Accessor.Attributes.OffsetAttribute";

    public static MethodResolution? Resolve(
        in ClassScan scan,
        IMethodSymbol method,
        AttributeData attribute,
        NamingConvention naming,
        List<DiagnosticInfo> diagnostics,
        LocationInfo? location)
    {
        // 明示されたテーブル名を優先し、未指定ならエンティティと命名規約から決定する。
        // Prefer an explicit table name, otherwise derive it from the entity and naming convention.
        var entityType = attribute.ConstructorArguments.Length > 0
            ? attribute.ConstructorArguments[0].Value as INamedTypeSymbol
            : null;
        string? table = null;
        foreach (var namedArgument in attribute.NamedArguments)
        {
            if ((namedArgument.Key == "Table") && (namedArgument.Value.Value is string tableValue))
            {
                table = tableValue;
            }
        }

        var tableName = table ?? (entityType is null ? null : (EntityTableName(entityType) ?? NameConverter.Convert(entityType.Name, naming)));
        // SDA1003: A table name must be specified or derived from the entity.
        // SDA1003: テーブル名の指定またはエンティティからの導出が必要。
        if (tableName is null)
        {
            diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.MissingTable, location, method.Name));
            return null;
        }

        var typeMaps = scan.TypeMaps;
        var container = scan.Container;
        var profile = scan.Profile;

        // 接続やキャンセル用の引数を除き、値パラメータとエンティティ列の束縛を構築する。
        // Exclude connection and cancellation arguments, then build value-parameter and entity-column bindings.
        var valueParamSymbols = method.Parameters
            .Where(x => (x.Type.ToDisplayString() != WellKnownTypeNames.CancellationToken) && !x.Type.InheritsFrom(WellKnownTypeNames.DbConnection) && !x.Type.InheritsFrom(WellKnownTypeNames.DbTransaction))
            .ToList();
        var valueParams = valueParamSymbols.Select(x => ResolveValueParam(x, typeMaps, naming)).ToArray();

        var entityParam = entityType is null
            ? null
            : valueParamSymbols.FirstOrDefault(x =>
                !HasAttribute(x, LimitAttributeName) &&
                !HasAttribute(x, OffsetAttributeName) &&
                SymbolEqualityComparer.Default.Equals(x.Type, entityType));
        var hasEntityType = entityType is not null;

        var entityColumns = entityType is null
            ? Enumerable.Empty<EntityColumn>()
            : ReadEntityColumns(entityType, naming);
        var columns = entityColumns
            .Select(x => ResolveColumn(x, method, container, profile, typeMaps, diagnostics, location))
            .ToArray();

        return new MethodResolution(
            method.Name,
            tableName,
            hasEntityType,
            entityType?.Name,
            entityParam?.Name,
            new EquatableArray<ColumnBinding>(columns),
            new EquatableArray<ParameterBinding>(valueParams));
    }

    private static ParameterBinding ResolveValueParam(IParameterSymbol parameter, Dictionary<string, TypeMapInfo> typeMaps, NamingConvention naming)
    {
        var typeName = parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var enumUnderlying = parameter.Type.GetEnumUnderlyingType();

        // パラメータ単位の明示 [DbType] が最優先。無ければ class/profile の [TypeMap] 既定を適用する。
        // An explicit parameter-scope [DbType] wins; otherwise the class/profile [TypeMap] default applies.
        var dbTypeExpression = MappingAttributeHelper.ResolveParameterDbType(parameter);
        int? size = null;
        if ((dbTypeExpression is null) && MappingAttributeHelper.TryGetTypeMap(parameter.Type, typeMaps, out var info))
        {
            dbTypeExpression = info.DbTypeExpression;
            size = info.Size;
        }

        var flags = ParameterFlags.None;
        if (HasAttribute(parameter, LimitAttributeName))
        {
            flags |= ParameterFlags.Limit;
        }
        if (HasAttribute(parameter, OffsetAttributeName))
        {
            flags |= ParameterFlags.Offset;
        }

        return new ParameterBinding(
            parameter.Name,
            typeName,
            ColumnName(parameter, naming),
            enumUnderlying?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            (enumUnderlying is not null) && (parameter.Type is INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T }),
            dbTypeExpression,
            size,
            flags);
    }

    private static ColumnBinding ResolveColumn(
        EntityColumn column,
        IMethodSymbol method,
        INamedTypeSymbol container,
        INamedTypeSymbol? profile,
        Dictionary<string, TypeMapInfo> typeMaps,
        List<DiagnosticInfo> diagnostics,
        LocationInfo? location)
    {
        var property = column.Symbol;
        var handler = MappingResolver.ResolveTypeHandler(property, method, container, profile);
        var explicitDbType = MappingAttributeHelper.ResolvePropertyDbType(property);

        if (MappingAttributeHelper.FindUndefinedDbType(property.GetAttributes()) is { } undefined)
        {
            diagnostics.Add(new DiagnosticInfo(
                BuilderDiagnostics.UndefinedEnumValue,
                location,
                "DbType",
                EnumValueHelper.ToText(undefined.ConstructorArguments[0]),
                method.Name,
                property.Name));
        }

        // SDA1007: 同じ型に [TypeHandler] と [TypeMap] が両方あると [TypeHandler] が優先される＝[TypeMap] 既定が死ぬので警告する。
        // SDA1007: a [TypeHandler] wins over a [TypeMap] for the same type; warn that the [TypeMap] default is dead.
        if ((handler is not null) && MappingAttributeHelper.TryGetTypeMap(property.Type, typeMaps, out _))
        {
            diagnostics.Add(new DiagnosticInfo(
                BuilderDiagnostics.TypeMapTypeHandlerConflict,
                location,
                container.Name,
                property.Type.ToDisplayString(),
                property.Name));
        }

        // 有効な converter があれば TConverter とその IValueConverter<TDb,TClr> 型引数を捕捉する。
        // When a valid converter applies, capture TConverter + its IValueConverter<TDb,TClr> type args.
        ConverterBinding? converter = null;
        if ((handler is not null) && ConverterScopeHelper.TryGetConverterTypes(handler, out var convDb, out var convClr))
        {
            converter = new ConverterBinding(
                handler.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                convDb.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                convClr.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
        }

        // DbType：プロパティ単位の明示 [DbType] が最優先。無ければ converter が無い場合に限り [TypeMap] 既定を適用する。
        // DbType: an explicit property-scope [DbType] wins; otherwise a [TypeMap] default applies only when no converter rewrites the value.
        string? dbTypeExpression = null;
        int? size = null;
        if (explicitDbType is not null)
        {
            dbTypeExpression = explicitDbType;
        }
        else if ((converter is null) && MappingAttributeHelper.TryGetTypeMap(property.Type, typeMaps, out var info))
        {
            dbTypeExpression = info.DbTypeExpression;
            size = info.Size;
        }

        var enumUnderlying = property.Type.GetEnumUnderlyingType();

        var flags = ColumnFlags.None;
        if (column.IsKey)
        {
            flags |= ColumnFlags.Key;
        }
        if (column.IsDatabaseManaged)
        {
            flags |= ColumnFlags.DatabaseManaged;
        }

        return new ColumnBinding(
            column.Column,
            column.PropertyName,
            enumUnderlying?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            (enumUnderlying is not null) && (property.Type is INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T }),
            converter,
            dbTypeExpression,
            size,
            flags);
    }

    // エンティティ型(基底クラスを含む)の public インスタンスプロパティ(getter あり)を列挙し、[Ignore] を除いて列リストを作る。
    // Enumerate the entity type's public instance properties (with a getter, including the base classes), excluding [Ignore], to build the column list.
    private static List<EntityColumn> ReadEntityColumns(INamedTypeSymbol entityType, NamingConvention naming)
    {
        var list = new List<EntityColumn>();
        foreach (var property in EntityPropertyHelper.GetInstanceProperties(entityType))
        {
            if ((property.DeclaredAccessibility != Accessibility.Public) || (property.GetMethod is null))
            {
                continue;
            }
            var columnAttribute = ColumnAttributeHelper.Read(property, naming);
            if (columnAttribute.IsIgnored)
            {
                continue;
            }
            list.Add(new EntityColumn(columnAttribute.ColumnName, property.Name, columnAttribute.IsKey, columnAttribute.KeyOrder, columnAttribute.IsDatabaseManaged, property));
        }

        var keys = list.Where(static x => x.IsKey).OrderBy(static x => x.KeyOrder).ToList();
        var keyIndex = 0;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].IsKey)
            {
                list[i] = keys[keyIndex++];
            }
        }
        return list;
    }

    // 列名解決：[Name("...")] があればその名前、無ければ [Naming] 規約を適用したパラメータ名。
    // Column name: the [Name("...")] value if present, otherwise the parameter name converted by the [Naming] convention.
    private static string ColumnName(IParameterSymbol parameter, NamingConvention naming)
        => parameter.GetAttributes()
            .FirstOrDefault(static x => x.AttributeClass?.ToDisplayString() == NameAttributeName)
            ?.ConstructorArguments.FirstOrDefault().Value as string ?? NameConverter.Convert(parameter.Name, naming);

    // エンティティクラスに付いた [Name] をテーブル名として返す(無ければ null)。明示名なので [Naming] 変換は掛けない。
    // Return the class-level [Name] of the entity type as the table name (null when absent). It is an explicit name, so [Naming] is not applied.
    private static string? EntityTableName(INamedTypeSymbol entityType)
        => entityType.GetAttributes()
            .FirstOrDefault(static x => x.AttributeClass?.ToDisplayString() == NameAttributeName)
            ?.ConstructorArguments.FirstOrDefault().Value as string;

    // 指定属性がパラメータに付いているか。
    // Whether the given attribute is present on the parameter.
    private static bool HasAttribute(IParameterSymbol parameter, string attributeName)
        => parameter.GetAttributes().Any(x => x.AttributeClass?.ToDisplayString() == attributeName);

    private readonly record struct EntityColumn(string Column, string PropertyName, bool IsKey, int KeyOrder, bool IsDatabaseManaged, IPropertySymbol Symbol);
}
