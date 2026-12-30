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
        ParameterPairing pairing,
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

        var schema = SchemaAttributeHelper.Resolve(method.GetAttributes()) ??
            (entityType is null ? null : SchemaAttributeHelper.Resolve(entityType.GetAttributes())) ??
            scan.ClassSchema ??
            scan.AssemblySchema;
        var scope = new ValueBindingScope(method, scan.Container, scan.Profile, scan.TypeMaps);

        // 接続やキャンセル用の引数を除き、値パラメータとエンティティ列の束縛を構築する。
        // Exclude connection and cancellation arguments, then build value-parameter and entity-column bindings.
        var valueParamSymbols = method.Parameters
            .Where(x => (x.Type.ToDisplayString() != WellKnownTypeNames.CancellationToken) && !x.Type.InheritsFrom(WellKnownTypeNames.DbConnection) && !x.Type.InheritsFrom(WellKnownTypeNames.DbTransaction))
            .ToList();

        var entityParam = entityType is null
            ? null
            : valueParamSymbols.FirstOrDefault(x =>
                !HasAttribute(x, LimitAttributeName) &&
                !HasAttribute(x, OffsetAttributeName) &&
                SymbolEqualityComparer.Default.Equals(x.Type, entityType));
        var hasEntityType = entityType is not null;

        var entityColumns = entityType is null
            ? []
            : ReadEntityColumns(entityType, naming);
        var returnsEntity = (entityType is not null) && ReturnsEntity(method.ReturnType, entityType);
        var columns = entityColumns
            .Select(x => ResolveColumn(x, scope, BindsValue(x), diagnostics, location))
            .ToArray();
        var borrowedProblems = new List<(IPropertySymbol Property, ValueBindingProblem Problem)>();
        var valueParams = ResolveValueParams(valueParamSymbols, entityColumns, pairing, scope, naming, borrowedProblems);
        if ((entityType is not null) && (entityParam is null) && (borrowedProblems.Count > 0))
        {
            foreach (var (property, problem) in borrowedProblems)
            {
                if (!returnsEntity || !EntityPropertyHelper.IsMapped(entityType, property, method.ContainingAssembly))
                {
                    diagnostics.Add(ToDiagnostic(problem, location, method.Name, property.Name));
                }
            }
        }

        ReportUnusedParameters(method.Name, valueParams, pairing, hasEntityType, entityParam?.Name, diagnostics, location);

        return new MethodResolution(
            method.Name,
            new TableBinding(schema, tableName),
            hasEntityType,
            entityType?.Name,
            entityParam?.Name,
            new EquatableArray<ColumnBinding>(columns),
            new EquatableArray<ParameterBinding>(valueParams),
            pairing == ParameterPairing.KeysInOrder ? ResolveConditions(columns, valueParams, entityParam?.Name) : []);

        bool BindsValue(EntityColumn column) =>
            (entityParam is not null) &&
            ((pairing != ParameterPairing.KeysInOrder) ||
             (column.IsKey && !(returnsEntity && EntityPropertyHelper.IsMapped(entityType!, column.Symbol, method.ContainingAssembly))));
    }

    private static EquatableArray<ConditionBinding> ResolveConditions(IEnumerable<ColumnBinding> columns, IEnumerable<ParameterBinding> parameters, string? entityParamName) =>
        new(entityParamName is null
            ? parameters
                .Where(static x => x.Flags == ParameterFlags.None)
                .Select(static x => new ConditionBinding(x.ColumnName, x.Name, CSharpIdentifier.Escape(x.Name), x.Binding))
            : columns
                .Where(static x => x.Flags.IsKey())
                .Select(x => new ConditionBinding(x.ColumnName, x.PropertyName, SqlEmit.MemberAccess(entityParamName, x.PropertyName), x.Binding)));

    private static void ReportUnusedParameters(
        string methodName,
        ParameterBinding[] parameters,
        ParameterPairing pairing,
        bool hasEntityType,
        string? entityParamName,
        List<DiagnosticInfo> diagnostics,
        LocationInfo? location)
    {
        if (((pairing == ParameterPairing.Entity) && (entityParamName is null)) ||
            ((pairing == ParameterPairing.Paging) && !hasEntityType))
        {
            return;
        }

        var limit = parameters.FirstOrDefault(static x => x.Flags.IsLimit());
        var offset = parameters.FirstOrDefault(static x => x.Flags.IsOffset());
        foreach (var parameter in parameters)
        {
            var used = pairing switch
            {
                ParameterPairing.None => false,
                ParameterPairing.Paging => ReferenceEquals(parameter, limit) || ReferenceEquals(parameter, offset),
                _ when entityParamName is not null => parameter.Name == entityParamName,
                _ => parameter.Flags == ParameterFlags.None
            };
            if (!used)
            {
                diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.ParameterUnused, location, methodName, parameter.Name));
            }
        }
    }

    private static bool ReturnsEntity(ITypeSymbol returnType, INamedTypeSymbol entityType)
    {
        var type = (returnType is INamedTypeSymbol { IsGenericType: true } named) &&
            (named.ConstructedFrom.ToDisplayString() is WellKnownTypeNames.TaskOfT or WellKnownTypeNames.TaskOfTResult or WellKnownTypeNames.ValueTaskOfT or WellKnownTypeNames.ValueTaskOfTResult or WellKnownTypeNames.AsyncEnumerableOfT)
                ? named.TypeArguments[0]
                : returnType;
        return SymbolEqualityComparer.Default.Equals(ConverterScopeHelper.UnwrapNullable(ValueBindingResolver.GetElementType(type) ?? type), entityType);
    }

    private static ParameterBinding[] ResolveValueParams(
        List<IParameterSymbol> parameters,
        List<EntityColumn> columns,
        ParameterPairing pairing,
        ValueBindingScope scope,
        NamingConvention naming,
        List<(IPropertySymbol Property, ValueBindingProblem Problem)> borrowedProblems)
    {
        var keys = columns.Where(static x => x.IsKey).ToList();
        var keyIndex = 0;
        var bindings = new ParameterBinding[parameters.Count];
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            var flags = ParameterFlags.None;
            if (HasAttribute(parameter, LimitAttributeName))
            {
                flags |= ParameterFlags.Limit;
            }
            if (HasAttribute(parameter, OffsetAttributeName))
            {
                flags |= ParameterFlags.Offset;
            }

            var columnName = ColumnName(parameter, naming);
            EntityColumn? column = null;
            if ((pairing is ParameterPairing.ByName or ParameterPairing.KeysInOrder) && (flags == ParameterFlags.None))
            {
                if ((pairing == ParameterPairing.KeysInOrder) && (keyIndex < keys.Count))
                {
                    var key = keys[keyIndex++];
                    column = key;
                    columnName = key.Column;
                }
                else
                {
                    column = FindColumn(columns, columnName);
                    if ((column is { } matched) && !HasAttribute(parameter, NameAttributeName))
                    {
                        columnName = matched.Column;
                    }
                }
            }

            var attributes = parameter.GetAttributes();
            IPropertySymbol? borrowed = null;
            if ((column is { } paired) && !ValueBindingResolver.HasValueAttributes(attributes) && IsSameValueType(parameter.Type, paired.Symbol.Type))
            {
                borrowed = paired.Symbol;
                attributes = paired.Symbol.GetColumnAttributes();
            }

            var problems = new List<ValueBindingProblem>();
            bindings[i] = new ParameterBinding(
                parameter.Name,
                parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                columnName,
                ValueBindingResolver.Resolve(parameter.Type, attributes, scope, false, problems),
                flags);

            if ((borrowed is not null) && (problems.Count > 0) && (ConverterScopeHelper.CollectHandlerConverters(attributes).Count > 0))
            {
                foreach (var problem in problems)
                {
                    if (IsConverterProblem(problem.Kind))
                    {
                        borrowedProblems.Add((borrowed, problem));
                    }
                }
            }
        }
        return bindings;
    }

    private static EntityColumn? FindColumn(List<EntityColumn> columns, string columnName)
    {
        foreach (var column in columns)
        {
            if (String.Equals(column.Column, columnName, StringComparison.OrdinalIgnoreCase))
            {
                return column;
            }
        }
        return null;
    }

    private static bool IsSameValueType(ITypeSymbol parameterType, ITypeSymbol propertyType) =>
        SymbolEqualityComparer.Default.Equals(ConverterScopeHelper.UnwrapNullable(parameterType), ConverterScopeHelper.UnwrapNullable(propertyType));

    private static ColumnBinding ResolveColumn(
        EntityColumn column,
        ValueBindingScope scope,
        bool bindsValues,
        List<DiagnosticInfo> diagnostics,
        LocationInfo? location)
    {
        var property = column.Symbol;
        var problems = new List<ValueBindingProblem>();
        var binding = ValueBindingResolver.Resolve(property.Type, property.GetColumnAttributes(), scope, false, problems);
        foreach (var problem in problems)
        {
            if (bindsValues || !IsConverterProblem(problem.Kind))
            {
                diagnostics.Add(ToDiagnostic(problem, location, scope.Method.Name, property.Name));
            }
        }

        // SDA1007: 同じ型に [TypeHandler] と [TypeMap] が両方あると [TypeHandler] が優先される＝[TypeMap] 既定が死ぬので警告する。
        // SDA1007: a [TypeHandler] wins over a [TypeMap] for the same type; warn that the [TypeMap] default is dead.
        if ((binding.Converter is not null) && MappingAttributeHelper.TryGetTypeMap(property.Type, scope.TypeMaps, out _))
        {
            diagnostics.Add(new DiagnosticInfo(
                BuilderDiagnostics.TypeMapTypeHandlerConflict,
                location,
                scope.Container.Name,
                property.Type.ToDisplayString(),
                property.Name));
        }

        var flags = ColumnFlags.None;
        if (column.IsKey)
        {
            flags |= ColumnFlags.Key;
        }
        if (column.IsDatabaseManaged)
        {
            flags |= ColumnFlags.DatabaseManaged;
        }

        return new ColumnBinding(column.Column, column.PropertyName, binding, flags);
    }

    private static bool IsConverterProblem(ValueBindingProblemKind kind) =>
        kind is ValueBindingProblemKind.ConverterNotIValueConverter or ValueBindingProblemKind.ConverterClrTypeMismatch or ValueBindingProblemKind.ConverterMethodsMissing or ValueBindingProblemKind.ConverterDuplicated;

    private static DiagnosticInfo ToDiagnostic(ValueBindingProblem problem, LocationInfo? location, string methodName, string propertyName) =>
        problem.Kind switch
        {
            ValueBindingProblemKind.UndefinedDbType => new DiagnosticInfo(BuilderDiagnostics.UndefinedEnumValue, location, "DbType", problem.Text, methodName, propertyName),
            ValueBindingProblemKind.DbTypeConflict => new DiagnosticInfo(BuilderDiagnostics.DbTypeAttributeConflict, location, methodName, propertyName),
            ValueBindingProblemKind.ProviderDbTypeNotSupported => new DiagnosticInfo(BuilderDiagnostics.DbTypeProviderEnumNotWhitelisted, location, problem.Text, methodName, propertyName),
            ValueBindingProblemKind.ConverterNotIValueConverter => new DiagnosticInfo(BuilderDiagnostics.ConverterNotIValueConverter, location, problem.Text, methodName, propertyName),
            ValueBindingProblemKind.ConverterClrTypeMismatch => new DiagnosticInfo(BuilderDiagnostics.ConverterTClrMismatch, location, methodName, propertyName),
            ValueBindingProblemKind.ConverterMethodsMissing => new DiagnosticInfo(BuilderDiagnostics.ConverterStaticAbstractMissing, location, problem.Text, methodName, propertyName),
            _ => new DiagnosticInfo(BuilderDiagnostics.TypeHandlerDuplicated, location, methodName, propertyName)
        };

    // エンティティ型(基底クラスを含む)の public インスタンスプロパティ(getter あり)を列挙し、[Ignore] を除いて列リストを作る。
    // Enumerate the entity type's public instance properties (with a getter, including the base classes), excluding [Ignore], to build the column list.
    private static List<EntityColumn> ReadEntityColumns(INamedTypeSymbol entityType, NamingConvention naming)
    {
        var list = new List<EntityColumn>();
        foreach (var property in entityType.GetInstanceProperties())
        {
            if ((property.DeclaredAccessibility != Accessibility.Public) || (property.GetOwnOrInheritedGetMethod() is null))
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
