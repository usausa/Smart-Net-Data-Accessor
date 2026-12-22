namespace Smart.Data.Accessor.Generator;

using System.Collections.Immutable;
using System.Data;
using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using Smart.Data.Accessor.Generator.Helpers;
using Smart.Data.Accessor.Generator.Models;
using Smart.Data.Accessor.Generator.Sql;
using Smart.Data.Accessor.Generator.Sql.Nodes;
using Smart.Data.Accessor.Shared;
using Smart.Data.Accessor.Shared.Helpers;

using SourceGenerateHelper;

// アクセサ宣言を検証して生成用モデルを構築し、SQL と参照の解決結果を統合する。
// 各段階で検出した問題は診断として保持し、生成可能なメソッドを後段へ渡す。
// Validates accessor declarations, builds generation models, and incorporates resolved SQL and references.
// Retains diagnostics from each stage and passes generatable methods to subsequent stages.
internal static class AccessorModelBuilder
{
    internal const string DataAccessorAttributeName = "Smart.Data.Accessor.Attributes.DataAccessorAttribute";
    internal const string ScriptHelperTypeName = "Smart.Data.Accessor.Scripts.ScriptHelper";
    private const string ExecuteAttributeName = "Smart.Data.Accessor.Attributes.ExecuteAttribute";
    private const string ExecuteScalarAttributeName = "Smart.Data.Accessor.Attributes.ExecuteScalarAttribute";
    private const string ExecuteReaderAttributeName = "Smart.Data.Accessor.Attributes.ExecuteReaderAttribute";
    private const string DirectSqlAttributeName = "Smart.Data.Accessor.Attributes.DirectSqlAttribute";
    private const string SqlAttributeName = "Smart.Data.Accessor.Attributes.SqlAttribute";
    private const string ReaderBehaviorAttributeName = "Smart.Data.Accessor.Attributes.ReaderBehaviorAttribute";
    private const string QueryAttributeName = "Smart.Data.Accessor.Attributes.QueryAttribute";
    private const string QueryFirstAttributeName = "Smart.Data.Accessor.Attributes.QueryFirstAttribute";
    private const string QueryFirstOrDefaultAttributeName = "Smart.Data.Accessor.Attributes.QueryFirstOrDefaultAttribute";
    private const string NameAttributeName = "Smart.Data.Accessor.Attributes.NameAttribute";
    private const string IgnoreAttributeName = "Smart.Data.Accessor.Attributes.IgnoreAttribute";
    private const string NotNullColumnAttributeName = "Smart.Data.Accessor.Attributes.NotNullColumnAttribute";
    private const string DbTypeAttributeName = "Smart.Data.Accessor.Attributes.DbTypeAttribute";
    // Roslyn のジェネリック型の元定義の表示名に合わせる。
    // Match Roslyn's display name for the original generic type definition.
    private const string DbTypeGenericAttributeName = "Smart.Data.Accessor.Attributes.DbTypeAttribute<TEnum>";
    private const string SqlSizeAttributeName = "Smart.Data.Accessor.Attributes.SqlSizeAttribute";
    private const string AnsiStringAttributeName = "Smart.Data.Accessor.Attributes.AnsiStringAttribute";
    private const string CommandTimeoutAttributeName = "Smart.Data.Accessor.Attributes.CommandTimeoutAttribute";
    private const string TimeoutAttributeName = "Smart.Data.Accessor.Attributes.TimeoutAttribute";
    private const string InjectAttributeName = "Smart.Data.Accessor.Attributes.InjectAttribute";
    private const string ProviderAttributeName = "Smart.Data.Accessor.Attributes.ProviderAttribute";
    private const string BindPrefixAttributeName = "Smart.Data.Accessor.Attributes.BindPrefixAttribute";
    private const string MethodNameAttributeName = "Smart.Data.Accessor.Attributes.MethodNameAttribute";
    private const string DirectionAttributeName = "Smart.Data.Accessor.Attributes.DirectionAttribute";
    private const string ProcedureAttributeName = "Smart.Data.Accessor.Attributes.ProcedureAttribute";
    private const string ExecuteConfigAttributeName = "Smart.Data.Accessor.Attributes.ExecuteConfigAttribute";
    private const string AccessorProfileAttributeName = "Smart.Data.Accessor.Attributes.AccessorProfileAttribute";
    private const string QueryBuilderAttributeName = "Smart.Data.Accessor.Attributes.QueryBuilderAttribute";
    private const string QueryBuilderMethodSuffix = "__QueryBuilder";
    private const string AsyncMethodSuffix = "Async";
    private const char DefaultBindMarker = '@';

    internal static Result<AccessorModel> BuildClassResult(GeneratorAttributeSyntaxContext context)
    {
        var diagnostics = new List<DiagnosticInfo>();
        var syntax = (TypeDeclarationSyntax)context.TargetNode;
        if (context.TargetSymbol is not INamedTypeSymbol classSymbol)
        {
            return new Result<AccessorModel>(null!, new EquatableArray<DiagnosticInfo>(diagnostics));
        }

        AccessorModel? model = null;
        if (syntax.Modifiers.All(x => x.Text != "partial"))
        {
            diagnostics.Add(new DiagnosticInfo(Diagnostics.InvalidClass, syntax.Identifier.GetLocation(), classSymbol.Name));
        }
        else if (classSymbol.IsStatic || classSymbol.IsAbstract || classSymbol.IsRecord || classSymbol.IsFileLocal)
        {
            diagnostics.Add(new DiagnosticInfo(Diagnostics.DataAccessorClassKind, syntax.Identifier.GetLocation(), classSymbol.ToDisplayString()));
        }
        else if (classSymbol.ContainingType is not null)
        {
            diagnostics.Add(new DiagnosticInfo(Diagnostics.DataAccessorClassNested, syntax.Identifier.GetLocation(), classSymbol.ToDisplayString()));
        }
        else if (classSymbol.IsGenericType || (classSymbol.TypeParameters.Length > 0))
        {
            diagnostics.Add(new DiagnosticInfo(Diagnostics.DataAccessorClassGeneric, syntax.Identifier.GetLocation(), classSymbol.ToDisplayString()));
        }
        else
        {
            model = BuildAccessorModel(diagnostics, classSymbol, context.SemanticModel.Compilation);
        }

        return new Result<AccessorModel>(model!, new EquatableArray<DiagnosticInfo>(diagnostics));
    }

    private static (Dictionary<string, string> SqlMap, HashSet<string> Collided) BuildSqlMap(
        ImmutableArray<(string Path, string Text)> sqlFiles)
    {
        // SDA0401: SQL files sharing a key are reported as collisions in the resolution stage.
        // SDA0401: 同じキーを持つ SQL ファイルは後段で衝突として診断する。
        var sqlMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var collidedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in sqlFiles)
        {
            if (!sqlMap.ContainsKey(entry.Path))
            {
                sqlMap[entry.Path] = entry.Text;
            }
            else
            {
                collidedKeys.Add(entry.Path);
            }
        }
        return (sqlMap, collidedKeys);
    }

    private static string MakeSqlKey(string className, MethodModel method) =>
        $"{className}.{method.SqlAlias ?? method.Name}";

    private static (string Key, bool IsFallback) ResolveSqlKey(
        Dictionary<string, string> sqlMap,
        HashSet<string> collidedKeys,
        string className,
        MethodModel method)
    {
        // 完全一致を優先し、ファイルがなければ Async を省いた名前を試す。
        // どちらもなければ診断で宣言名を示すため完全一致のキーを返す。
        // Prefer an exact match, then try omitting Async if no file exists.
        // If neither exists, retain the exact key so diagnostics refer to the declared name.
        var exactKey = MakeSqlKey(className, method);
        if (sqlMap.ContainsKey(exactKey) || collidedKeys.Contains(exactKey))
        {
            return (exactKey, false);
        }

        var name = method.SqlAlias ?? method.Name;
        if ((name.Length <= AsyncMethodSuffix.Length) ||
            !name.EndsWith(AsyncMethodSuffix, StringComparison.Ordinal))
        {
            return (exactKey, false);
        }

        var fallbackKey = $"{className}.{name[..^AsyncMethodSuffix.Length]}";
        return sqlMap.ContainsKey(fallbackKey) || collidedKeys.Contains(fallbackKey)
            ? (fallbackKey, true)
            : (exactKey, false);
    }

    internal static Result<AccessorModel> CompleteModel(
        Result<AccessorModel> result,
        ImmutableArray<(string Path, string Text)> sqlFiles,
        CancellationToken cancellation)
    {
        var diagnostics = new List<DiagnosticInfo>(result.Diagnostics);
        if (result.Value is not { } model)
        {
            return new Result<AccessorModel>(null!, new EquatableArray<DiagnosticInfo>(diagnostics));
        }

        // SQL ファイルと各メソッドの完全一致キーを把握し、フォールバック先の所有者を判別する。
        // Index SQL files and exact method keys to identify the owner of each fallback file.
        var (sqlMap, collidedKeys) = BuildSqlMap(sqlFiles);
        var ownedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var method in model.Methods)
        {
            ownedKeys.Add(MakeSqlKey(model.ClassName, method));
        }

        // SQL ソースの競合や欠落を診断し、有効なメソッドの SQL を生成用モデルに取り込む。
        // Diagnose conflicting or missing SQL sources and incorporate valid SQL into the generation model.
        var keptMethods = new List<MethodModel>();
        var fallbacks = new List<string>(model.FallbackSignatures);
        foreach (var method in model.Methods)
        {
            cancellation.ThrowIfCancellationRequested();
            var isBuilder = method.BuilderMethodName is not null;
            var isProcedure = method.ProcedureName is not null;
            var isDirectSql = method.SqlSource == SqlSource.DirectSql;
            var (sqlKey, isFallbackKey) = ResolveSqlKey(sqlMap, collidedKeys, model.ClassName, method);
            // 別メソッドのファイルは共有できるが、ファイル併存の診断は所有者側だけで報告する。
            // A file owned by another method can be shared, but only its owner reports coexistence diagnostics.
            var ownedByOther = isFallbackKey && ownedKeys.Contains(sqlKey);
            var hasOwnSqlFile = !ownedByOther && sqlMap.ContainsKey(sqlKey);

            if (!ownedByOther && collidedKeys.Contains(sqlKey))
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.SqlFileNameCollision, method.Location, method.Name, sqlKey + ".sql"));
                fallbacks.Add(method.Signature);
                continue;
            }

            if (method.InlineSqlText is not null)
            {
                // SDA0402: Inline SQL cannot coexist with a corresponding SQL file.
                // SDA0402: インライン SQL と対応する SQL ファイルは併用できない。
                if (hasOwnSqlFile)
                {
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.SqlHasSqlFile, method.Location, method.Name, sqlKey + ".sql"));
                    fallbacks.Add(method.Signature);
                    continue;
                }
                keptMethods.Add(method);
                continue;
            }

            if (isDirectSql)
            {
                // SDA0403: Direct SQL cannot coexist with a corresponding SQL file.
                // SDA0403: 直接指定 SQL と対応する SQL ファイルは併用できない。
                if (hasOwnSqlFile)
                {
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.DirectSqlHasSqlFile, method.Location, method.Name, sqlKey + ".sql"));
                    fallbacks.Add(method.Signature);
                    continue;
                }
                keptMethods.Add(method);
                continue;
            }

            if (isBuilder || isProcedure)
            {
                // SDA0404 / SDA0405: Builders and procedures cannot have a corresponding SQL file.
                // SDA0404 / SDA0405: ビルダーとストアドプロシージャは対応する SQL ファイルを持てない。
                if (hasOwnSqlFile)
                {
                    diagnostics.Add(new DiagnosticInfo(
                        isBuilder ? Diagnostics.BuilderAndSqlBothPresent : Diagnostics.ProcedureHasSqlFile,
                        method.Location,
                        method.Name,
                        sqlKey + ".sql"));
                    fallbacks.Add(method.Signature);
                    continue;
                }

                keptMethods.Add(method);
                continue;
            }

            // SDA0406: A file-based method requires a matching SQL file.
            // SDA0406: ファイル方式のメソッドには対応する SQL ファイルが必要。
            if (!sqlMap.TryGetValue(sqlKey, out var sql))
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.SqlNotFound, method.Location, method.Name, sqlKey + ".sql"));
                fallbacks.Add(method.Signature);
                continue;
            }

            var pendingReferences = new List<PendingReference>();
            var implicitBindings = new List<ImplicitBinding>();
            var (code, staticSql, staticParam, outputBindings, methodUsings) =
                BuildSqlEmitCode(diagnostics, pendingReferences, implicitBindings, method.Name, method.Location, method.Parameters, sql, method.BindMarker);
            keptMethods.Add(method with
            {
                SqlEmitCode = code,
                StaticSqlText = staticSql,
                StaticParameterCode = staticParam,
                OutputBindings = new(outputBindings),
                Usings = new(methodUsings),
                PendingReferences = new(pendingReferences),
                ImplicitBindings = new(implicitBindings)
            });
        }

        // SDA0016: Diagnose injected dependencies unused by both code and SQL.
        // SDA0016: コードと SQL の両方で使われていない注入依存を診断する。
        var sqlKeyPrefix = model.ClassName + ".";
        foreach (var inject in model.Injects)
        {
            if (inject.ReferencedInCode)
            {
                continue;
            }
            var referencedInSql = sqlMap.Any(x =>
                x.Key.StartsWith(sqlKeyPrefix, StringComparison.Ordinal) &&
                StringHelper.ContainsWholeWordIdentifier(x.Value, inject.Name))
                || keptMethods.Any(x =>
                    (x.InlineSqlText is not null) &&
                    StringHelper.ContainsWholeWordIdentifier(x.InlineSqlText, inject.Name));
            if (!referencedInSql)
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.InjectNotReferenced, model.Location, model.ClassName, inject.Name));
            }
        }

        var completedModel = model with { Methods = new(keptMethods), FallbackSignatures = new(fallbacks) };
        return new Result<AccessorModel>(
            completedModel,
            new EquatableArray<DiagnosticInfo>(diagnostics));
    }

    private static char? ResolveBindMarker(ImmutableArray<AttributeData> attributes)
    {
        foreach (var attribute in attributes)
        {
            if ((attribute.AttributeClass?.ToDisplayString() == BindPrefixAttributeName) &&
                (attribute.ConstructorArguments.Length > 0) &&
                (attribute.ConstructorArguments[0].Value is char ch))
            {
                return ch;
            }
        }
        return null;
    }

    private static void ReportInvalidNamingValue(List<DiagnosticInfo> diagnostics, ImmutableArray<AttributeData> attributes)
    {
        // SDA0005: Report invalid naming values once, at the attribute.
        // SDA0005: 無効な命名規則を属性の位置に一度だけ報告する。
        if (NamingAttributeHelper.FindInvalid(attributes, out var value) is { } attribute)
        {
            diagnostics.Add(new DiagnosticInfo(
                Diagnostics.NamingValueUndefined,
                attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(),
                value.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private static void ReportUndefinedEnumValue(List<DiagnosticInfo> diagnostics, AttributeData attribute, string attributeName, TypedConstant value, Location? fallback)
    {
        diagnostics.Add(new DiagnosticInfo(
            Diagnostics.UndefinedEnumValue,
            attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? fallback,
            attributeName,
            EnumValueHelper.ToText(value)));
    }

    private static AccessorModel? BuildAccessorModel(
        List<DiagnosticInfo> diagnostics,
        INamedTypeSymbol classSymbol,
        Compilation compilation)
    {
        // クラスとアセンブリから共通の命名・束縛設定を解決し、プロファイルを含めて検証する。
        // Resolve shared naming and binding settings from the class and assembly, validating the profile settings.
        var assemblyAttributes = classSymbol.ContainingAssembly is { } asm
            ? asm.GetAttributes()
            : [];
        var classAttributes = classSymbol.GetAttributes();
        var assemblyMarker = ResolveBindMarker(assemblyAttributes);
        var classMarker = ResolveBindMarker(classAttributes) ?? assemblyMarker;

        ReportInvalidNamingValue(diagnostics, assemblyAttributes);
        ReportInvalidNamingValue(diagnostics, classAttributes);
        var classNaming = NamingAttributeHelper.Resolve(classAttributes) ?? NamingAttributeHelper.Resolve(assemblyAttributes);

        var profileSymbol = MappingAttributeHelper.ResolveProfile(classSymbol);

        var typeMaps = MappingAttributeHelper.BuildTypeMapLookup(classSymbol, profileSymbol);
        foreach (var (attribute, value) in MappingAttributeHelper.FindUndefinedTypeMaps(classSymbol, profileSymbol))
        {
            ReportUndefinedEnumValue(diagnostics, attribute, "TypeMap", value, classSymbol.Locations.FirstOrDefault());
        }

        var injectNames = CollectInjectNames(classSymbol);

        // データメソッドの宣言と属性を検証し、実装に必要なモデルを構築する。
        // Validate data method declarations and attributes, building models for implementation.
        var methods = new List<MethodModel>();
        var handled = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var seenMethodNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var member in classSymbol.GetMembers().OfType<IMethodSymbol>())
        {
            if (member.MethodKind != MethodKind.Ordinary)
            {
                continue;
            }

            if (!member.IsPartialDefinition)
            {
                // SDA0101: Data methods must be partial; ordinary helpers are ignored.
                // SDA0101: データメソッドには partial が必要で、通常のヘルパーは対象外。
                if (HasDataMethodAttribute(member))
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.InvalidMethod,
                        member.Locations.FirstOrDefault(),
                        member.Name));
                }
                continue;
            }

            // SDA0102: An implementation already exists.
            // SDA0102: 実装が既に存在する。
            if (member.PartialImplementationPart is not null)
            {
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.PartialMethodAlreadyImplemented,
                    member.Locations.FirstOrDefault(),
                    member.Name));
                continue;
            }

            MethodType? methodType = null;
            string? builder = null;
            string? sqlAlias = null;
            string? procedureName = null;
            string? inlineSql = null;
            LocationInfo? inlineSqlLocation = null;
            ExpressionSyntax? inlineSqlArgument = null;
            int? readerBehavior = null;
            var isDirectSql = false;
            var isQueryFirstOrDefault = false;
            var executionKindCount = 0;
            foreach (var attribute in member.GetAttributes())
            {
                var fullName = attribute.AttributeClass?.ToDisplayString();
                if (fullName == ExecuteAttributeName)
                {
                    methodType = MethodType.Execute;
                    executionKindCount++;
                }
                else if (fullName == ExecuteScalarAttributeName)
                {
                    methodType = MethodType.ExecuteScalar;
                    executionKindCount++;
                }
                else if (fullName == ExecuteReaderAttributeName)
                {
                    methodType = MethodType.ExecuteReader;
                    executionKindCount++;
                }
                else if (fullName == DirectSqlAttributeName)
                {
                    isDirectSql = true;
                }
                else if ((fullName == QueryAttributeName) || (fullName == QueryFirstAttributeName))
                {
                    methodType = MethodType.Query;
                    executionKindCount++;
                }
                else if (fullName == QueryFirstOrDefaultAttributeName)
                {
                    methodType = MethodType.Query;
                    isQueryFirstOrDefault = true;
                    executionKindCount++;
                }
                else if (IsQueryBuilderAttribute(attribute.AttributeClass))
                {
                    builder = member.Name + QueryBuilderMethodSuffix;
                }
                else if ((fullName == MethodNameAttributeName) &&
                    (attribute.ConstructorArguments.Length > 0) &&
                    (attribute.ConstructorArguments[0].Value is string aliasValue) &&
                    !String.IsNullOrEmpty(aliasValue))
                {
                    sqlAlias = aliasValue;
                    // SDA0103: SQL aliases must be unique within the class.
                    // SDA0103: SQL の別名はクラス内で一意にする。
                    if (seenMethodNames.ContainsKey(aliasValue))
                    {
                        diagnostics.Add(new DiagnosticInfo(
                            Diagnostics.MethodNameDuplicated,
                            member.Locations.FirstOrDefault(),
                            classSymbol.Name,
                            aliasValue));
                    }
                    else
                    {
                        seenMethodNames[aliasValue] = member.Name;
                    }
                }
                else if ((fullName == ProcedureAttributeName) &&
                    (attribute.ConstructorArguments.Length > 0) &&
                    (attribute.ConstructorArguments[0].Value is string procName))
                {
                    procedureName = procName;
                    // SDA0110: Warn when the procedure name is empty.
                    // SDA0110: プロシージャ名が空の場合は警告する。
                    if (String.IsNullOrEmpty(procName))
                    {
                        diagnostics.Add(new DiagnosticInfo(
                            Diagnostics.ProcedureNameEmpty,
                            member.Locations.FirstOrDefault(),
                            member.Name));
                    }
                }
                else if ((fullName == SqlAttributeName) &&
                    (attribute.ConstructorArguments.Length > 0) &&
                    (attribute.ConstructorArguments[0].Value is string sqlText))
                {
                    // Associate inline SQL diagnostics with the source literal.
                    // インライン SQL の診断を記述位置に対応付ける。
                    inlineSql = sqlText;
                    var attributeSyntax = attribute.ApplicationSyntaxReference?.GetSyntax() as AttributeSyntax;
                    inlineSqlArgument = attributeSyntax?.ArgumentList?.Arguments.FirstOrDefault()?.Expression;
                    var argumentLocation = attributeSyntax?.ArgumentList?.Arguments.FirstOrDefault()?.GetLocation();
                    inlineSqlLocation = argumentLocation is not null ? LocationInfo.CreateFrom(argumentLocation) : null;
                    // SDA0111: Warn when inline SQL is empty.
                    // SDA0111: インライン SQL が空の場合は警告する。
                    if (String.IsNullOrEmpty(sqlText))
                    {
                        diagnostics.Add(new DiagnosticInfo(
                            Diagnostics.SqlTextEmpty,
                            member.Locations.FirstOrDefault(),
                            member.Name));
                    }
                }
                else if ((fullName == ReaderBehaviorAttributeName) &&
                    (attribute.ConstructorArguments.Length > 0) &&
                    (attribute.ConstructorArguments[0].Value is int behaviorValue))
                {
                    if (EnumValueHelper.IsDefined(attribute.ConstructorArguments[0]))
                    {
                        readerBehavior = behaviorValue;
                    }
                    else
                    {
                        ReportUndefinedEnumValue(diagnostics, attribute, "ReaderBehavior", attribute.ConstructorArguments[0], member.Locations.FirstOrDefault());
                    }
                }
            }

            // 実行種別を必須とし、SQL ソースやリーダー設定との不正な組み合わせを除外する。
            // Require an execution kind and reject incompatible SQL sources or reader settings.
            // SDA0104: A command source requires an execution kind.
            // SDA0104: コマンドソースには実行種別が必要。
            if (methodType is null)
            {
                if (isDirectSql || (procedureName is not null) || (builder is not null) || (inlineSql is not null))
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.ExecutionKindMissing,
                        member.Locations.FirstOrDefault(),
                        member.Name));
                }
                continue;
            }

            // SDA0105: Execution kinds are mutually exclusive.
            // SDA0105: 実行種別は複数指定できない。
            if (executionKindCount >= 2)
            {
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.ExecutionKindDuplicated,
                    member.Locations.FirstOrDefault(),
                    member.Name));
                continue;
            }

            // SDA0106: Procedure and direct SQL are mutually exclusive.
            // SDA0106: プロシージャと直接指定 SQL は併用できない。
            if (isDirectSql && (procedureName is not null))
            {
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.ProcedureDirectSqlConflict,
                    member.Locations.FirstOrDefault(),
                    member.Name));
                continue;
            }

            // SDA0107: A query builder cannot be combined with another command source.
            // SDA0107: クエリビルダーと別のコマンドソースは併用できない。
            if ((builder is not null) && (isDirectSql || (procedureName is not null)))
            {
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.BuilderAndCommandSourceConflict,
                    member.Locations.FirstOrDefault(),
                    member.Name));
                continue;
            }

            // SDA0108: Inline SQL cannot be combined with another command source.
            // SDA0108: インライン SQL と別のコマンドソースは併用できない。
            if ((inlineSql is not null) && (isDirectSql || (procedureName is not null) || (builder is not null)))
            {
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.SqlAndCommandSourceConflict,
                    member.Locations.FirstOrDefault(),
                    member.Name));
                continue;
            }

            // SDA0109: Reader behavior applies only to ExecuteReader.
            // SDA0109: リーダーの動作指定は ExecuteReader 専用。
            if ((readerBehavior is not null) && (methodType != MethodType.ExecuteReader))
            {
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.ReaderBehaviorInvalidMethod,
                    member.Locations.FirstOrDefault(),
                    member.Name));
                continue;
            }

            if (isDirectSql)
            {
                // SDA0201: The first non-structural parameter must supply the SQL string.
                // SDA0201: 接続などを除く最初の引数には SQL 文字列が必要。
                var firstUsable = member.Parameters.FirstOrDefault(x =>
                    (x.Type.ToDisplayString() != WellKnownTypeNames.CancellationToken) &&
                    !x.Type.InheritsFrom(WellKnownTypeNames.DbConnection) &&
                    !x.Type.InheritsFrom(WellKnownTypeNames.DbTransaction));
                if ((firstUsable is null) ||
                    (firstUsable.Type.SpecialType != SpecialType.System_String))
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.DirectSqlFirstParamNotString,
                        member.Locations.FirstOrDefault(),
                        member.Name));
                    continue;
                }
            }

            // SDA0202: Explicit parameter names must be unique within the method.
            // SDA0202: 明示されたパラメータ名はメソッド内で一意にする。
            var seenParamNames = new Dictionary<string, IParameterSymbol>(StringComparer.Ordinal);
            var sawNameDuplicate = false;
            foreach (var parameter in member.Parameters)
            {
                var nameAttribute = parameter.GetAttributes().FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == NameAttributeName);
                if ((nameAttribute is null) || (nameAttribute.ConstructorArguments.Length == 0))
                {
                    continue;
                }
                if ((nameAttribute.ConstructorArguments[0].Value is not string mappedName) || String.IsNullOrEmpty(mappedName))
                {
                    continue;
                }
                if (seenParamNames.ContainsKey(mappedName))
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.NameDuplicated,
                        parameter.Locations.FirstOrDefault() ?? member.Locations.FirstOrDefault(),
                        member.Name,
                        mappedName));
                    sawNameDuplicate = true;
                }
                else
                {
                    seenParamNames[mappedName] = parameter;
                }
            }
            if (sawNameDuplicate)
            {
                continue;
            }

            // メソッド固有の設定を共通設定より優先し、引数の型・変換・方向を束縛モデルに反映する。
            // Prefer method settings over shared defaults and model argument types, conversions, and directions.
            ReportInvalidNamingValue(diagnostics, member.GetAttributes());
            var methodNaming = NamingAttributeHelper.Resolve(member.GetAttributes()) ?? classNaming ?? NamingConvention.None;
            var isTwoWaySql = (procedureName is null) && !isDirectSql && (builder is null);

            var parameters = member.Parameters.Select(x =>
            {
                string? dbTypeExpression = null;
                int? size = null;
                var direction = ParameterDirectionType.Input;
                string? providerParamTypeName = null;
                string? providerPropertyName = null;
                string? providerValueExpression = null;
                var sawNonGenericDbType = false;
                var sawGenericDbType = false;
                foreach (var attribute in x.GetAttributes())
                {
                    var attributeClass = attribute.AttributeClass;
                    var attributeName = attributeClass?.ToDisplayString();
                    if ((attributeName == DbTypeAttributeName) && (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is int dbTypeValue))
                    {
                        if (EnumValueHelper.IsDefined(attribute.ConstructorArguments[0]))
                        {
                            dbTypeExpression = $"(global::System.Data.DbType){dbTypeValue}";
                        }
                        else
                        {
                            ReportUndefinedEnumValue(diagnostics, attribute, "DbType", attribute.ConstructorArguments[0], x.Locations.FirstOrDefault());
                        }
                        sawNonGenericDbType = true;
                    }
                    else if ((attributeClass is not null) && attributeClass.IsGenericType &&
                             (attributeClass.OriginalDefinition.ToDisplayString() == DbTypeGenericAttributeName) &&
                             (attributeClass.TypeArguments.Length > 0) &&
                             (attribute.ConstructorArguments.Length > 0))
                    {
                        sawGenericDbType = true;
                        var enumType = attributeClass.TypeArguments[0];
                        var enumName = enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                        var rawEnumName = enumType.ToDisplayString();
                        var ctorVal = attribute.ConstructorArguments[0].Value;
                        if ((ctorVal is not null) && TryGetProviderDbTypeMapping(rawEnumName, out var providerName, out var propName, out var routeAsBclDbType))
                        {
                            var rawVal = Convert.ToInt64(ctorVal, CultureInfo.InvariantCulture)
                                .ToString(CultureInfo.InvariantCulture);
                            var enumValueExpression = rawVal.StartsWith("-", StringComparison.Ordinal) ? $"({enumName})({rawVal})" : $"({enumName}){rawVal}";
                            if (routeAsBclDbType)
                            {
                                dbTypeExpression = enumValueExpression;
                            }
                            else
                            {
                                providerParamTypeName = providerName;
                                providerPropertyName = propName;
                                providerValueExpression = enumValueExpression;
                            }
                        }
                        else
                        {
                            diagnostics.Add(new DiagnosticInfo(
                                Diagnostics.DbTypeProviderEnumNotWhitelisted,
                                x.Locations.FirstOrDefault(),
                                member.Name,
                                x.Name,
                                rawEnumName));
                        }
                    }
                    else if (attributeName == AnsiStringAttributeName)
                    {
                        dbTypeExpression ??= "global::System.Data.DbType.AnsiString";
                    }
                    else if ((attributeName == SqlSizeAttributeName) && (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is int sizeValue))
                    {
                        size = sizeValue;
                    }
                    else if ((attributeName == DirectionAttributeName) && (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is int directionValue))
                    {
                        if (!EnumValueHelper.IsDefined(attribute.ConstructorArguments[0]))
                        {
                            ReportUndefinedEnumValue(diagnostics, attribute, "Direction", attribute.ConstructorArguments[0], x.Locations.FirstOrDefault());
                            continue;
                        }

                        direction = (ParameterDirection)directionValue switch
                        {
                            ParameterDirection.Output => ParameterDirectionType.Output,
                            ParameterDirection.InputOutput => ParameterDirectionType.InputOutput,
                            ParameterDirection.ReturnValue => ParameterDirectionType.ReturnValue,
                            _ => ParameterDirectionType.Input
                        };
                    }
                }
                if (sawNonGenericDbType && sawGenericDbType)
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.DbTypeAttributeConflict,
                        x.Locations.FirstOrDefault(),
                        member.Name,
                        x.Name));
                }

                // OUT / InputOutput パラメータは具体的な DbType を必要とする(無いと sql_variant 扱いになる)。
                // 明示的な [DbType] / プロバイダ DbType が無ければ CLR 型から推論する。
                // OUT / InputOutput parameters need a concrete DbType (otherwise sql_variant).
                // Infer it from the CLR type when no explicit [DbType] / provider DbType is present.
                if ((dbTypeExpression is null) && (providerParamTypeName is null) &&
                    (direction is ParameterDirectionType.Output or ParameterDirectionType.InputOutput))
                {
                    dbTypeExpression = InferDbTypeExpression(x.Type);
                }

                var refKind = x.RefKind switch
                {
                    RefKind.Out => ParameterRefKind.Out,
                    RefKind.Ref => ParameterRefKind.Ref,
                    _ => ParameterRefKind.None
                };
                var enumUnderlying = x.Type.GetEnumUnderlyingType();
                var enumUnderlyingName = enumUnderlying?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var isNullableEnumParam = (enumUnderlying is not null) && (x.Type is INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T });

                // このパラメータの [TypeHandler<>] を member → method → class → profile のスコープ鎖で解決する。
                // 解決できれば束縛値は TConverter.ToDb(...) 経由で書き込む。構造パラメータは converter を持たない。
                // Resolve a [TypeHandler<>] for this parameter across the member -> method -> class -> profile scope chain.
                // When present, the bound value is written via TConverter.ToDb(...). Structural parameters never carry a converter.
                string? converterName = null;
                var converterNullableValue = false;
                string? converterDbName = null;
                string? converterClrName = null;
                if ((x.Type.ToDisplayString() != WellKnownTypeNames.CancellationToken) &&
                    !x.Type.InheritsFrom(WellKnownTypeNames.DbConnection) && !x.Type.InheritsFrom(WellKnownTypeNames.DbTransaction))
                {
                    var paramScope = new ConverterResolver.Scope(member, classSymbol, profileSymbol);
                    if (ConverterResolver.Resolve(diagnostics, member, x.Name, x.GetAttributes(), x.Type, paramScope) is { } paramConv)
                    {
                        converterName = paramConv.ConverterTypeFullName;
                        converterNullableValue = (x.Type is INamedTypeSymbol namedType) && namedType.IsGenericType &&
                            (namedType.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T);
                        converterDbName = paramConv.DbType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                        converterClrName = paramConv.ClrType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    }
                }

                // 明示的な [DbType]/[AnsiString]、プロバイダ DbType、converter のいずれも効かないとき、class/profile の [TypeMap] が DbType を与える
                // (converter は値を TDb に書き換えるので、その DbType は CLR 型ではなく converter が決める)。
                // A class/profile [TypeMap] supplies the DbType when no explicit [DbType]/[AnsiString], provider DbType, or
                // converter applies (a converter rewrites the value to TDb, so its DbType is governed by the converter, not the CLR type).
                if ((dbTypeExpression is null) && (converterName is null) && (providerParamTypeName is null) &&
                    MappingAttributeHelper.TryGetTypeMap(x.Type, typeMaps, out var typeMap))
                {
                    dbTypeExpression = typeMap.DbTypeExpression;
                    size ??= typeMap.Size;
                }

                // [Procedure]/[DirectSql] メソッドの POCO 引数は public プロパティ 1 つにつき 1 パラメータへ展開される(引数自体は束縛しない)。
                // 2-way SQL メソッドは POCO メンバを /*@ arg.Prop */ で参照するので、ここでの展開は限定的。
                // A POCO argument on a [Procedure]/[DirectSql] method expands into one parameter per public property (the
                // argument itself is not bound). 2-way SQL methods reference POCO members via /*@ arg.Prop */ instead, so expansion is limited here.
                IReadOnlyList<PocoBindProperty>? pocoProperties = null;
                if (((procedureName is not null) || isDirectSql) &&
                    (x.RefKind == RefKind.None) &&
                    IsPocoParameter(x.Type))
                {
                    pocoProperties = BuildPocoProperties(diagnostics, member, classSymbol, profileSymbol, (INamedTypeSymbol)x.Type, x.Name, methodNaming);
                }

                // SDA0508: /*@ arg.Member */ の最初のメンバーの候補(アクセサから参照できるフィールド・プロパティ・イベント)。
                // SDA0508: candidates for the first member of /*@ arg.Member */ (fields / properties / events the accessor can reference).
                var memberNames = CollectMemberNames(compilation, classSymbol, x.Type);

                var implicitNames = default(EquatableArray<string>);
                var implicitPathNames = default(EquatableArray<string>);
                var implicitStaticMembers = default(EquatableArray<string>);
                if (isTwoWaySql && (x.RefKind != RefKind.Out) && IsPocoParameter(x.Type))
                {
                    (implicitNames, implicitPathNames, implicitStaticMembers) = CollectImplicitNames(compilation, classSymbol, member, (INamedTypeSymbol)x.Type, injectNames);
                }

                return new ParameterModel(
                    x.Name,
                    x.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    x.Type.ToDisplayString() == WellKnownTypeNames.CancellationToken,
                    x.Type.InheritsFrom(WellKnownTypeNames.DbConnection),
                    x.Type.InheritsFrom(WellKnownTypeNames.DbTransaction),
                    direction,
                    refKind,
                    dbTypeExpression,
                    size,
                    enumUnderlyingName,
                    isNullableEnumParam,
                    providerParamTypeName,
                    providerPropertyName,
                    providerValueExpression,
                    converterName,
                    converterNullableValue,
                    converterDbName,
                    converterClrName,
                    pocoProperties is { } pp ? new EquatableArray<PocoBindProperty>(pp) : (EquatableArray<PocoBindProperty>?)null,
                    new EquatableArray<string>(memberNames),
                    implicitNames,
                    implicitPathNames,
                    implicitStaticMembers);
            }).ToList();

            // 接続の供給元と実行時設定を決め、戻り値の形と結果マッピングを検証する。
            // Determine the connection source and execution settings, then validate return shapes and result mapping.
            var connectionParam = parameters.FirstOrDefault(x => x.IsDbConnection);
            var transactionParam = parameters.FirstOrDefault(x => x.IsDbTransaction);
            ConnectionPattern connectionPattern;
            if (transactionParam is not null)
            {
                connectionPattern = ConnectionPattern.TransactionArg;
            }
            else if (connectionParam is not null)
            {
                connectionPattern = ConnectionPattern.ConnectionArg;
            }
            else
            {
                connectionPattern = ConnectionPattern.None;
            }

            // メソッドレベルの [CommandTimeout(N)] / [Timeout(N)]。
            // Method-level [CommandTimeout(N)] / [Timeout(N)].
            int? commandTimeout = null;
            foreach (var memberAttribute in member.GetAttributes())
            {
                var attributeName = memberAttribute.AttributeClass?.ToDisplayString();
                if (((attributeName == CommandTimeoutAttributeName) || (attributeName == TimeoutAttributeName)) &&
                    (memberAttribute.ConstructorArguments.Length > 0) &&
                    (memberAttribute.ConstructorArguments[0].Value is int seconds))
                {
                    commandTimeout = seconds;
                }
            }

            var shape = ClassifyReturn(member.ReturnType, out var scalarName, out var elementName, out var entitySymbol);
            if (shape is null)
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.UnsupportedReturn, member.Locations.FirstOrDefault(), member.Name, member.ReturnType.ToDisplayString()));
                continue;
            }

            if (isQueryFirstOrDefault)
            {
                if (shape is ReturnShape.List or ReturnShape.TaskList or ReturnShape.IteratorEnumerable or ReturnShape.AsyncEnumerable)
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.QueryFirstOrDefaultReturnsCollection,
                        member.Locations.FirstOrDefault(),
                        member.Name,
                        member.ReturnType.ToDisplayString()));
                    continue;
                }
                if (entitySymbol is { IsReferenceType: true, NullableAnnotation: NullableAnnotation.NotAnnotated })
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.QueryFirstOrDefaultReturnsNonNullable,
                        member.Locations.FirstOrDefault(),
                        member.Name,
                        member.ReturnType.ToDisplayString()));
                }
            }

            // SDA0302: Execute has a restricted set of return types.
            // SDA0302: Execute の戻り値型には制限がある。
            if ((methodType == MethodType.Execute) && !IsValidExecuteReturn(shape.Value, member.ReturnType))
            {
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.ExecuteReturnInvalid,
                    member.Locations.FirstOrDefault(),
                    member.Name,
                    member.ReturnType.ToDisplayString()));
                continue;
            }

            // SDA0303 / SDA0310: Validate reader returns and report the caller's disposal responsibility.
            // SDA0303 / SDA0310: リーダーの戻り値を検証し、呼び出し側の破棄責任を通知する。
            if (methodType == MethodType.ExecuteReader)
            {
                if (!IsReaderShape(shape.Value))
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.ExecuteReaderInvalidReturn,
                        member.Locations.FirstOrDefault(),
                        member.Name,
                        member.ReturnType.ToDisplayString()));
                    continue;
                }
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.ExecuteReaderRequiresUsing,
                    member.Locations.FirstOrDefault(),
                    member.Name));
            }

            // SDA0308: Async iterators require an [EnumeratorCancellation] parameter.
            // SDA0308: 非同期イテレーターには [EnumeratorCancellation] 引数が必要。
            if (shape == ReturnShape.AsyncEnumerable)
            {
                var cancellationParameter = member.Parameters.FirstOrDefault(x => x.Type.ToDisplayString() == WellKnownTypeNames.CancellationToken);
                var hasEnumeratorCancellation = (cancellationParameter is not null) && cancellationParameter.GetAttributes()
                    .Any(x => x.AttributeClass?.ToDisplayString() == WellKnownTypeNames.EnumeratorCancellationAttribute);
                if (!hasEnumeratorCancellation)
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.AsyncEnumerableMissingEnumeratorCancellation,
                        member.Locations.FirstOrDefault(),
                        member.Name));
                }
            }

            IReadOnlyList<ColumnInfo>? queryColumns = null;
            var useRecordPrimaryCtor = false;
            if (methodType == MethodType.Query)
            {
                var mapTarget = elementName is not null ? entitySymbol : null;
                if (mapTarget is null)
                {
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.UnsupportedReturn, member.Locations.FirstOrDefault(), member.Name, member.ReturnType.ToDisplayString()));
                    continue;
                }
                var (columns, ctorPath) = BuildColumnInfos(diagnostics, member, mapTarget, classSymbol, profileSymbol, methodNaming);
                queryColumns = columns;
                useRecordPrimaryCtor = ctorPath;
                // SDA0307: Query results require at least one mappable column.
                // SDA0307: Query の結果にはマッピング可能な列が必要。
                if (!columns.Any(static x => !x.Ignored))
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.QueryElementHasNoMappableColumns,
                        member.Locations.FirstOrDefault(),
                        member.Name,
                        mapTarget.Name));
                    continue;
                }
                if (ctorPath)
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.RecordPrimaryConstructorPath,
                        member.Locations.FirstOrDefault(),
                        member.Name,
                        mapTarget.Name));
                }
            }

            var methodMarker = ResolveBindMarker(member.GetAttributes()) ?? classMarker ?? DefaultBindMarker;

            string? sqlEmitCode = null;
            string? staticSqlText = null;
            string? staticParameterCode = null;
            IReadOnlyList<OutputBinding> outputBindings = Array.Empty<OutputBinding>();
            IReadOnlyList<UsingDirective> methodUsings = Array.Empty<UsingDirective>();
            string? directSqlParameterName = null;

            // SDA0204: Async procedures cannot use out/ref parameters.
            // SDA0204: 非同期プロシージャでは out/ref 引数を使えない。
            if ((procedureName is not null) && IsAsyncShape(shape.Value))
            {
                foreach (var parameterSymbol in member.Parameters)
                {
                    if (parameterSymbol.RefKind is RefKind.Out or RefKind.Ref)
                    {
                        diagnostics.Add(new DiagnosticInfo(
                            Diagnostics.AsyncProcedureRefParam,
                            parameterSymbol.Locations.FirstOrDefault(),
                            member.Name,
                            parameterSymbol.Name));
                    }
                }
            }

            // SDA0205 / SDA0207: Validate parameter direction and ref-kind combinations.
            // SDA0205 / SDA0207: パラメータの方向と ref 種別の組み合わせを検証する。
            var directionAllowed = (methodType is MethodType.Execute or MethodType.ExecuteScalar) || isDirectSql || (procedureName is not null);
            foreach (var parameterSymbol in member.Parameters)
            {
                var parameterModel = parameters.FirstOrDefault(x => x.Name == parameterSymbol.Name);
                if ((parameterModel is null) || parameterModel.IsCancellationToken || parameterModel.IsDbConnection || parameterModel.IsDbTransaction)
                {
                    continue;
                }
                if (parameterModel.Direction == ParameterDirectionType.Input)
                {
                    continue;
                }
                if (!directionAllowed)
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.DirectionOnUnsupportedMethod,
                        parameterSymbol.Locations.FirstOrDefault(),
                        member.Name,
                        parameterModel.Name));
                    continue;
                }
                // SDA0206: ReturnValue parameters are not supported.
                // SDA0206: ReturnValue パラメータは使用できない。
                if (parameterModel.Direction == ParameterDirectionType.ReturnValue)
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.ReturnValueDirectionNotAllowed,
                        parameterSymbol.Locations.FirstOrDefault(),
                        member.Name,
                        parameterModel.Name));
                    continue;
                }
                var refKindOk = parameterModel.Direction switch
                {
                    ParameterDirectionType.Output => parameterModel.RefKind is ParameterRefKind.Out or ParameterRefKind.Ref,
                    ParameterDirectionType.InputOutput => parameterModel.RefKind == ParameterRefKind.Ref,
                    _ => true
                };
                if (!refKindOk)
                {
                    var refKindName = parameterModel.RefKind switch
                    {
                        ParameterRefKind.Out => "out",
                        ParameterRefKind.Ref => "ref",
                        _ => "(none)"
                    };
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.DirectionRefKindMismatch,
                        parameterSymbol.Locations.FirstOrDefault(),
                        member.Name,
                        parameterModel.Name,
                        parameterModel.Direction.ToString(),
                        refKindName));
                }
            }

            if (isDirectSql)
            {
                // Direct SQL source and output bindings.
                // 直接指定 SQL の入力元と出力束縛。
                var sqlParam = parameters.FirstOrDefault(x =>
                    !x.IsCancellationToken &&
                    !x.IsDbConnection &&
                    !x.IsDbTransaction &&
                    (x.TypeFullName == "string"));
                directSqlParameterName = sqlParam?.Name;

                // SDA0208: The SQL source argument cannot be an output parameter.
                // SDA0208: SQL の入力元となる引数は出力パラメータにできない。
                foreach (var parameterSymbol in member.Parameters)
                {
                    var parameterModel = parameters.FirstOrDefault(x => x.Name == parameterSymbol.Name);
                    if ((parameterModel is null) || parameterModel.IsCancellationToken || parameterModel.IsDbConnection || parameterModel.IsDbTransaction)
                    {
                        continue;
                    }
                    if ((parameterModel.Name == directSqlParameterName) && (parameterModel.Direction != ParameterDirectionType.Input))
                    {
                        diagnostics.Add(new DiagnosticInfo(
                            Diagnostics.DirectSqlCommandTextDirection,
                            parameterSymbol.Locations.FirstOrDefault(),
                            member.Name,
                            parameterModel.Name));
                    }
                }

                outputBindings = parameters
                    .Where(x => (x.PocoProperties is null) && !x.IsCancellationToken && !x.IsDbConnection && !x.IsDbTransaction)
                    .Where(x => x.Name != directSqlParameterName)
                    .Where(x => x.Direction is ParameterDirectionType.Output or ParameterDirectionType.InputOutput)
                    .Select(x => new OutputBinding(
                        x.Name,
                        $"__op_{x.Name}"))
                    .Concat(PocoOutputBindings(parameters))
                    .ToList();
            }
            else if (procedureName is not null)
            {
                // Stored procedure output bindings.
                // ストアドプロシージャの出力束縛。
                outputBindings = parameters
                    .Where(x => (x.PocoProperties is null) && (x.Direction != ParameterDirectionType.Input))
                    .Select(x => new OutputBinding(
                        x.Name,
                        $"__op_{x.Name}"))
                    .Concat(PocoOutputBindings(parameters))
                    .ToList();
            }

            // Scalar return conversion.
            // スカラー戻り値の変換。
            string? scalarConverterName = null;
            string? scalarConverterDbType = null;
            var scalarSymbol = shape.Value switch
            {
                ReturnShape.Scalar => member.ReturnType,
                ReturnShape.TaskScalar or ReturnShape.ValueTaskScalar =>
                    (member.ReturnType as INamedTypeSymbol)?.TypeArguments.FirstOrDefault(),
                _ => null
            };
            if (scalarSymbol is not null)
            {
                var returnScope = new ConverterResolver.Scope(member, classSymbol, profileSymbol);
                if (ConverterResolver.Resolve(diagnostics, member, "return", member.GetReturnTypeAttributes(), scalarSymbol, returnScope) is { } scalarConv)
                {
                    scalarConverterName = scalarConv.ConverterTypeFullName;
                    scalarConverterDbType = scalarConv.DbType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                }
            }

            var mapsProcedureReturnValue = (procedureName is not null) &&
                (shape.Value is ReturnShape.Scalar or ReturnShape.TaskScalar or ReturnShape.ValueTaskScalar);

            // Parse inline SQL here while its syntax is available for precise diagnostics.
            // 正確な診断位置を得るため、構文情報がある段階でインライン SQL を解析する。
            var pendingReferences = new List<PendingReference>();
            var implicitBindings = new List<ImplicitBinding>();
            if (inlineSql is not null)
            {
                var (inlineCode, inlineStaticSql, inlineStaticParam, inlineOutputs, inlineUsings) = BuildSqlEmitCode(
                    diagnostics,
                    pendingReferences,
                    implicitBindings,
                    member.Name,
                    inlineSqlLocation,
                    parameters,
                    inlineSql,
                    methodMarker,
                    CreateSqlOffsetLocationFactory(inlineSqlArgument));
                sqlEmitCode = inlineCode;
                staticSqlText = inlineStaticSql;
                staticParameterCode = inlineStaticParam;
                outputBindings = inlineOutputs;
                methodUsings = inlineUsings;
            }

            var sqlSource = builder is not null
                ? SqlSource.QueryBuilder
                : procedureName is not null
                    ? SqlSource.Procedure
                    : isDirectSql
                        ? SqlSource.DirectSql
                        : SqlSource.TwoWaySql;

            handled.Add(member);
            methods.Add(new MethodModel(
                member.Name,
                methodType.Value,
                sqlSource,
                member.DeclaredAccessibility,
                member.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                shape.Value,
                scalarName,
                elementName,
                parameters.ToArray(),
                connectionPattern,
                connectionParam?.Name,
                transactionParam?.Name,
                methodMarker,
                builder,
                procedureName,
                directSqlParameterName,
                sqlAlias,
                sqlEmitCode,
                staticSqlText,
                staticParameterCode,
                queryColumns is { } columnList ? new EquatableArray<ColumnInfo>(columnList) : (EquatableArray<ColumnInfo>?)null,
                outputBindings.ToArray(),
                useRecordPrimaryCtor,
                commandTimeout,
                methodUsings.ToArray(),
                scalarConverterName,
                scalarConverterDbType,
                mapsProcedureReturnValue,
                member.Locations.FirstOrDefault() is { } methodLocation ? LocationInfo.CreateFrom(methodLocation) : null,
                inlineSql,
                inlineSqlLocation,
                readerBehavior,
                GetImplementationSignature(member),
                pendingReferences.ToArray(),
                implicitBindings.ToArray()));
        }

        var fallbacks = new List<string>();
        foreach (var member in classSymbol.GetMembers().OfType<IMethodSymbol>())
        {
            if (member.IsPartialDefinition && (member.PartialImplementationPart is null) &&
                !handled.Contains(member) && HasDataMethodAttribute(member))
            {
                fallbacks.Add(GetImplementationSignature(member));
            }
        }

        if ((methods.Count == 0) && (fallbacks.Count == 0))
        {
            return null;
        }

        var ns = classSymbol.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : classSymbol.ContainingNamespace.ToDisplayString();

        // Class-level dependencies and provider configuration.
        // クラス単位の依存関係とプロバイダー設定。
        string? providerName = null;
        var injects = new List<InjectModel>();
        var seenInjectNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attribute in classSymbol.GetAttributes())
        {
            var attributeName = attribute.AttributeClass?.ToDisplayString();
            if ((attributeName == InjectAttributeName) &&
                (attribute.ConstructorArguments.Length >= 2) &&
                (attribute.ConstructorArguments[0].Value is INamedTypeSymbol injectType) &&
                (attribute.ConstructorArguments[1].Value is string injectName) &&
                !String.IsNullOrEmpty(injectName))
            {
                // SDA0007: Inject names must be unique.
                // SDA0007: Inject 名は重複できない。
                if (!seenInjectNames.Add(injectName))
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.InjectNameDuplicated,
                        classSymbol.Locations.FirstOrDefault() ?? Location.None,
                        classSymbol.Name,
                        injectName));
                    continue;
                }

                // SDA0008: Inject names cannot conflict with existing or generated members.
                // SDA0008: Inject 名は既存または生成されるメンバーと重複できない。
                if (HasUserDeclaredFieldOrProperty(classSymbol, injectName) || (injectName is "__dbProvider" or "__providerSelector"))
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.InjectNameConflictsWithMember,
                        classSymbol.Locations.FirstOrDefault() ?? Location.None,
                        classSymbol.Name,
                        injectName));
                    continue;
                }

                if (!IsLikelyResolvableInjectType(injectType))
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.InjectTypeNotResolvable,
                        classSymbol.Locations.FirstOrDefault() ?? Location.None,
                        classSymbol.Name,
                        injectType.ToDisplayString(),
                        injectName));
                }

                injects.Add(new InjectModel(
                    injectType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    injectName));
            }
            else if ((attributeName == ProviderAttributeName) &&
                (attribute.ConstructorArguments.Length >= 1) &&
                (attribute.ConstructorArguments[0].Value is string pName))
            {
                providerName = pName;
                // SDA0014: Warn when the provider name is empty.
                // SDA0014: プロバイダー名が空の場合は警告する。
                if (String.IsNullOrEmpty(pName))
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.ProviderNameEmpty,
                        classSymbol.Locations.FirstOrDefault() ?? Location.None,
                        classSymbol.Name));
                }
            }
            else if ((attributeName == ExecuteConfigAttributeName) &&
                (attribute.ConstructorArguments.Length >= 1) &&
                (attribute.ConstructorArguments[0].Value is INamedTypeSymbol profileType))
            {
                var profileAttrs = profileType.GetAttributes();
                var hasProfile = profileAttrs.Any(x => x.AttributeClass?.ToDisplayString() == AccessorProfileAttributeName);
                // SDA0009: The configured type must be an accessor profile.
                // SDA0009: 設定された型はアクセサプロファイルである必要がある。
                if (!hasProfile)
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.ExecuteConfigProfileInvalid,
                        classSymbol.Locations.FirstOrDefault() ?? Location.None,
                        classSymbol.Name,
                        profileType.ToDisplayString()));
                }
                var profileHasConfig = profileAttrs.Any(x => x.AttributeClass?.ToDisplayString() == ExecuteConfigAttributeName);
                // SDA0010: Profiles cannot refer to another profile.
                // SDA0010: プロファイルから別のプロファイルを参照できない。
                if (profileHasConfig)
                {
                    diagnostics.Add(new DiagnosticInfo(
                        Diagnostics.ProfileCircularReference,
                        classSymbol.Locations.FirstOrDefault() ?? Location.None,
                        profileType.Name));
                }
            }
        }

        var requiresFactory = methods.Any(x => x.ConnectionPattern == ConnectionPattern.None);

        // SDA0015: Warn when no method uses the named provider.
        // SDA0015: 指定されたプロバイダーを使うメソッドがなければ警告する。
        if ((providerName is not null) && (methods.Count > 0) && !requiresFactory)
        {
            diagnostics.Add(new DiagnosticInfo(
                Diagnostics.ProviderOnPatternAOnlyAccessor,
                classSymbol.Locations.FirstOrDefault() ?? Location.None,
                classSymbol.Name,
                providerName));
        }

        // SDA0016: Record code references; SQL references are checked later.
        // SDA0016: コードからの参照を記録し、SQL からの参照は後で確認する。
        for (var i = 0; i < injects.Count; i++)
        {
            var injectedName = injects[i].Name;
            var referencedInCode = classSymbol.DeclaringSyntaxReferences.Any(x =>
                x.GetSyntax().DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == injectedName));
            injects[i] = injects[i] with { ReferencedInCode = referencedInCode };
        }

        return new AccessorModel(
            ns,
            classSymbol.Name,
            classSymbol.DeclaredAccessibility,
            providerName,
            requiresFactory,
            injects.ToArray(),
            methods.ToArray(),
            classSymbol.Locations.FirstOrDefault() is { } classLocation ? LocationInfo.CreateFrom(classLocation) : null,
            classSymbol.Interfaces.FirstOrDefault()?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            fallbacks.ToArray());
    }

    private static bool IsWritable(IMethodSymbol setter, IAssemblySymbol assembly) =>
        setter.DeclaredAccessibility switch
        {
            Accessibility.Public => true,
            Accessibility.Internal or Accessibility.ProtectedOrInternal => setter.ContainingAssembly.GivesAccessTo(assembly),
            _ => false
        };

    private static bool IsObsoleteError(ISymbol symbol) =>
        symbol.IsObsolete(out var isError) && isError;

    private static string GetImplementationSignature(IMethodSymbol method) =>
        method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is MethodDeclarationSyntax definition
            ? method.GetImplementationSignature(definition)
            : string.Empty;

    private static EquatableArray<string> CollectMemberNames(Compilation compilation, INamedTypeSymbol classSymbol, ITypeSymbol type)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var roots = type is ITypeParameterSymbol typeParameter ? typeParameter.ConstraintTypes : [type];
        foreach (var root in roots)
        {
            for (var current = root; current is not null; current = current.BaseType)
            {
                AddMemberNames(names, compilation, classSymbol, current);
            }
            foreach (var interfaceType in root.AllInterfaces)
            {
                AddMemberNames(names, compilation, classSymbol, interfaceType);
            }
        }
        return new EquatableArray<string>(names.ToArray());
    }

    private static void AddMemberNames(HashSet<string> names, Compilation compilation, INamedTypeSymbol classSymbol, ITypeSymbol owner)
    {
        foreach (var member in owner.GetMembers())
        {
            if ((member is IPropertySymbol { IsIndexer: false } or IFieldSymbol or IEventSymbol) &&
                ((member.DeclaredAccessibility == Accessibility.Public) || compilation.IsSymbolAccessibleWithin(member, classSymbol)))
            {
                names.Add(member.Name);
            }
        }
    }

    private static HashSet<string> CollectInjectNames(INamedTypeSymbol classSymbol)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attribute in classSymbol.GetAttributes())
        {
            if ((attribute.AttributeClass?.ToDisplayString() == InjectAttributeName) &&
                (attribute.ConstructorArguments.Length >= 2) &&
                (attribute.ConstructorArguments[1].Value is string name))
            {
                names.Add(name);
            }
        }
        return names;
    }

    private static (EquatableArray<string> Names, EquatableArray<string> PathNames, EquatableArray<string> StaticMembers) CollectImplicitNames(
        Compilation compilation,
        INamedTypeSymbol classSymbol,
        IMethodSymbol method,
        INamedTypeSymbol type,
        HashSet<string> injectNames)
    {
        if (method.Locations.FirstOrDefault() is not { SourceTree: { } tree } location)
        {
            return (default, default, default);
        }

        var semanticModel = compilation.GetSemanticModel(tree);
        var position = location.SourceSpan.Start;
        var names = new List<string>();
        var pathNames = new List<string>();
        var staticMembers = new List<string>();
        var staticMemberSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in EntityPropertyHelper.GetInstanceProperties(type))
        {
            if ((property.GetMethod is not { } getter) ||
                !compilation.IsSymbolAccessibleWithin(getter, classSymbol) ||
                injectNames.Contains(property.Name) ||
                names.Contains(property.Name))
            {
                continue;
            }

            var symbols = semanticModel.LookupSymbols(position, name: property.Name);
            if (symbols.Any(static x => x.Kind is SymbolKind.Field or SymbolKind.Property or SymbolKind.Event or SymbolKind.Local or SymbolKind.Parameter or SymbolKind.RangeVariable))
            {
                continue;
            }

            names.Add(property.Name);
            if (!symbols.All(static x => x.Kind is SymbolKind.Method or SymbolKind.NamedType))
            {
                continue;
            }

            pathNames.Add(property.Name);
            foreach (var path in symbols.OfType<INamedTypeSymbol>().SelectMany(x => EnumerateStaticMemberPaths(semanticModel, position, x)))
            {
                if (staticMemberSet.Add(path))
                {
                    staticMembers.Add(path);
                }
            }
        }
        return (new EquatableArray<string>(names), new EquatableArray<string>(pathNames), new EquatableArray<string>(staticMembers));
    }

    private static IEnumerable<string> EnumerateStaticMemberPaths(SemanticModel semanticModel, int position, INamedTypeSymbol type) =>
        type.GetMembers()
            .Where(x => x.CanBeReferencedByName && (x.IsStatic || (x is INamedTypeSymbol)) && semanticModel.IsAccessible(position, x))
            .Select(x => type.Name + "." + x.Name);

    internal static Result<AccessorModel> ResolveReferences(
        Result<AccessorModel> result,
        Compilation compilation,
        CancellationToken cancellation)
    {
        if ((result.Value is not { } model) || !model.Methods.Any(static x => (x.PendingReferences.Count > 0) || (x.ImplicitBindings.Count > 0)))
        {
            return result;
        }

        var usings = model.Methods.SelectMany(static x => x.Usings).Distinct().ToList();
        var skipCheck = usings.Count > 0;
        var injectNames = new HashSet<string>(model.Injects.Select(static x => x.Name), StringComparer.Ordinal);
        var helperType = compilation.GetTypeByMetadataName(ScriptHelperTypeName);
        var diagnostics = new List<DiagnosticInfo>(result.Diagnostics);
        var methods = new List<MethodModel>();
        var fallbacks = new List<string>(model.FallbackSignatures);
        (HashSet<string> Values, HashSet<string> Paths)? imports = null;
        foreach (var method in model.Methods)
        {
            cancellation.ThrowIfCancellationRequested();
            var resolved = true;
            foreach (var reference in method.PendingReferences)
            {
                if (skipCheck || IsResolvable(compilation, method.Location, reference, injectNames, helperType))
                {
                    continue;
                }

                resolved = false;
                diagnostics.Add(reference.ParameterName is null
                    ? new DiagnosticInfo(Diagnostics.UndefinedSqlParameter, reference.Location, method.Name, reference.Text)
                    : new DiagnosticInfo(Diagnostics.SqlPropertyNotFound, reference.Location, method.Name, reference.ParameterName, reference.Text, reference.TypeFullName!));
            }

            foreach (var binding in method.ImplicitBindings)
            {
                imports ??= CollectPragmaImports(compilation, method.Location, usings);
                var imported = imports.Value.Values.Contains(binding.Name) ||
                               ((binding.Member is not null) &&
                                (imports.Value.Paths.Contains(binding.Name) || imports.Value.Paths.Contains(binding.Name + "." + binding.Member)));
                if (binding.ParameterNames.Count == 1)
                {
                    if (imported)
                    {
                        resolved = false;
                        diagnostics.Add(new DiagnosticInfo(Diagnostics.ImplicitPropertyConflictsWithPragma, binding.Location, method.Name, binding.Name, binding.ParameterNames[0]));
                    }
                }
                else if (!imported)
                {
                    resolved = false;
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.ImplicitPropertyAmbiguous, binding.Location, method.Name, binding.Name, String.Join(", ", binding.ParameterNames)));
                }
            }

            if (resolved)
            {
                methods.Add(method with { PendingReferences = default, ImplicitBindings = default });
            }
            else
            {
                fallbacks.Add(method.Signature);
            }
        }

        return new Result<AccessorModel>(
            model with { Methods = new(methods), FallbackSignatures = new(fallbacks) },
            new EquatableArray<DiagnosticInfo>(diagnostics));
    }

    private static bool IsResolvable(Compilation compilation, LocationInfo? location, PendingReference reference, HashSet<string> injectNames, INamedTypeSymbol? helperType)
    {
        if ((reference.ParameterName is null) &&
            (injectNames.Contains(reference.LookupName) ||
             (reference.LookupName is "this" or "base") ||
             (helperType?.GetMembers(reference.LookupName).Length > 0)))
        {
            return true;
        }

        var tree = location is null ? null : compilation.SyntaxTrees.FirstOrDefault(x => x.FilePath == location.FilePath);
        if (tree is null)
        {
            return true;
        }

        var semanticModel = compilation.GetSemanticModel(tree);
        var position = location!.TextSpan.Start;
        if (reference.ParameterName is null)
        {
            return semanticModel.LookupSymbols(position, name: reference.LookupName).Length > 0;
        }

        var type = semanticModel.GetSpeculativeTypeInfo(position, SyntaxFactory.ParseTypeName(reference.TypeFullName!), SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        return (type is null) || (type.TypeKind == TypeKind.Error) ||
               (semanticModel.LookupSymbols(position, type, reference.LookupName, includeReducedExtensionMethods: true).Length > 0);
    }

    private static (HashSet<string> Values, HashSet<string> Paths) CollectPragmaImports(Compilation compilation, LocationInfo? location, List<UsingDirective> usings)
    {
        var values = new HashSet<string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var tree = (usings.Count == 0) || (location is null) ? null : compilation.SyntaxTrees.FirstOrDefault(x => x.FilePath == location.FilePath);
        if (tree is null)
        {
            return (values, paths);
        }

        var semanticModel = compilation.GetSemanticModel(tree);
        var position = location!.TextSpan.Start;
        foreach (var directive in usings)
        {
            var name = directive.Name;
            var isStatic = directive.IsStatic;
            if (!isStatic && name.StartsWith("static ", StringComparison.Ordinal))
            {
                isStatic = true;
                name = name[7..].Trim();
            }

            var equals = name.IndexOf('=');
            if (equals >= 0)
            {
                paths.Add(name[..equals].Trim());
                continue;
            }

            var symbol = semanticModel.GetSpeculativeSymbolInfo(position, SyntaxFactory.ParseName(name), SpeculativeBindingOption.BindAsTypeOrNamespace).Symbol;
            if (isStatic && (symbol is INamedTypeSymbol type))
            {
                foreach (var member in type.GetMembers())
                {
                    if (!semanticModel.IsAccessible(position, member))
                    {
                        continue;
                    }
                    if (member is INamedTypeSymbol nestedType)
                    {
                        paths.UnionWith(EnumerateStaticMemberPaths(semanticModel, position, nestedType));
                    }
                    else if (member.IsStatic && (member is IFieldSymbol or IPropertySymbol or IEventSymbol))
                    {
                        values.Add(member.Name);
                    }
                }
            }
            else if (!isStatic && (symbol is INamespaceSymbol ns))
            {
                foreach (var member in ns.GetTypeMembers())
                {
                    if (semanticModel.IsAccessible(position, member))
                    {
                        paths.UnionWith(EnumerateStaticMemberPaths(semanticModel, position, member));
                    }
                }
            }
        }
        return (values, paths);
    }

    private static bool IsValidExecuteReturn(ReturnShape shape, ITypeSymbol returnType) => shape switch
    {
        ReturnShape.Void or ReturnShape.Task or ReturnShape.ValueTask => true,
        ReturnShape.Scalar => returnType.SpecialType == SpecialType.System_Int32,
        ReturnShape.TaskScalar or ReturnShape.ValueTaskScalar =>
            (returnType is INamedTypeSymbol named) &&
            (named.TypeArguments.Length == 1) &&
            (named.TypeArguments[0].SpecialType == SpecialType.System_Int32),
        _ => false
    };

    private static bool HasUserDeclaredFieldOrProperty(INamedTypeSymbol classSymbol, string name)
    {
        foreach (var member in classSymbol.GetMembers(name))
        {
            if (member.IsImplicitlyDeclared)
            {
                continue;
            }
            if (member is IFieldSymbol or IPropertySymbol)
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsLikelyResolvableInjectType(INamedTypeSymbol type)
    {
        // SDA0013: 値型や未構築のオープンジェネリックは警告する。IServiceProvider.GetService がこれらに対して通常 null を返すため。
        // SDA0013: warn for value types or unconstructed open generics, since IServiceProvider.GetService typically returns null for these.
        if (type.IsValueType)
        {
            return false;
        }
        if (type.IsUnboundGenericType || (type.TypeParameters.Length > type.TypeArguments.Length))
        {
            return false;
        }
        return true;
    }

    private static bool IsReaderType(ITypeSymbol type)
    {
        if (type.InheritsFrom(WellKnownTypeNames.DbDataReader))
        {
            return true;
        }
        if (type.ToDisplayString() == WellKnownTypeNames.DataReader)
        {
            return true;
        }
        foreach (var interfaceSymbol in type.AllInterfaces)
        {
            if (interfaceSymbol.ToDisplayString() == WellKnownTypeNames.DataReader)
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryGetProviderDbTypeMapping(
        string enumFullyQualifiedName,
        out string providerParameterTypeFullName,
        out string providerPropertyName,
        out bool routeAsBclDbType)
    {
        // Map supported enums to parameter types and properties; route DbType through the standard path.
        // 対応する enum をパラメータ型とプロパティに対応付け、DbType は標準経路で処理する。
        switch (enumFullyQualifiedName)
        {
            case "System.Data.DbType":
                providerParameterTypeFullName = "global::System.Data.Common.DbParameter";
                providerPropertyName = "DbType";
                routeAsBclDbType = true;
                return true;
            case "System.Data.SqlDbType":
                providerParameterTypeFullName = "global::Microsoft.Data.SqlClient.SqlParameter";
                providerPropertyName = "SqlDbType";
                routeAsBclDbType = false;
                return true;
            case "MySql.Data.MySqlClient.MySqlDbType":
                providerParameterTypeFullName = "global::MySql.Data.MySqlClient.MySqlParameter";
                providerPropertyName = "MySqlDbType";
                routeAsBclDbType = false;
                return true;
            case "MySqlConnector.MySqlDbType":
                providerParameterTypeFullName = "global::MySqlConnector.MySqlParameter";
                providerPropertyName = "MySqlDbType";
                routeAsBclDbType = false;
                return true;
            case "NpgsqlTypes.NpgsqlDbType":
                providerParameterTypeFullName = "global::Npgsql.NpgsqlParameter";
                providerPropertyName = "NpgsqlDbType";
                routeAsBclDbType = false;
                return true;
            case "Oracle.ManagedDataAccess.Client.OracleDbType":
                providerParameterTypeFullName = "global::Oracle.ManagedDataAccess.Client.OracleParameter";
                providerPropertyName = "OracleDbType";
                routeAsBclDbType = false;
                return true;
            default:
                providerParameterTypeFullName = string.Empty;
                providerPropertyName = string.Empty;
                routeAsBclDbType = false;
                return false;
        }
    }

    private static ReturnShape? ClassifyReturn(
        ITypeSymbol returnType,
        out string? scalarName,
        out string? elementName,
        out INamedTypeSymbol? elementSymbol)
    {
        scalarName = null;
        elementName = null;
        elementSymbol = null;

        if (returnType.SpecialType == SpecialType.System_Void)
        {
            return ReturnShape.Void;
        }

        // T[] / Memory<T> / ImmutableArray<T> / HashSet<T> / Tuple / 匿名型は戻り値型として恒久的に廃止(SDA0301)。
        // T[] / Memory<T> / ImmutableArray<T> / HashSet<T> / Tuple / anonymous types are permanently retired as return types (SDA0301).
        if (IsDisallowedReturnType(returnType))
        {
            return null;
        }

        if (IsReaderType(returnType))
        {
            scalarName = returnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            return ReturnShape.Reader;
        }

        if (returnType is INamedTypeSymbol named)
        {
            var typeName = named.ConstructedFrom.ToDisplayString();

            // Task / ValueTask(非ジェネリック)。
            // Task / ValueTask (non-generic).
            if (typeName == WellKnownTypeNames.Task)
            {
                return ReturnShape.Task;
            }
            if (typeName == WellKnownTypeNames.ValueTask)
            {
                return ReturnShape.ValueTask;
            }

            if (named.IsGenericType)
            {
                var arg = named.TypeArguments[0];

                if (typeName is WellKnownTypeNames.TaskOfTResult or WellKnownTypeNames.TaskOfT)
                {
                    if (IsDisallowedReturnType(arg))
                    {
                        return null;
                    }
                    if (IsReaderType(arg))
                    {
                        scalarName = arg.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                        return ReturnShape.TaskReader;
                    }
                    if (IsListLike(arg, out elementName, out elementSymbol))
                    {
                        return ReturnShape.TaskList;
                    }
                    scalarName = arg.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    // 同期スカラー分岐と同様、プリミティブ(SpecialType 集合)は elementSymbol を null に保つ：
                    // スカラー形の誤 Query は sync/async とも SDA0301 に揃える(非マップ型のコレクション要素は SDA0307)。
                    // As in the sync scalar branch, primitives (the SpecialType set) keep elementSymbol null so a
                    // scalar-shaped misuse of Query reports SDA0301 in both sync and async (an unmappable collection
                    // element reports SDA0307).
                    elementSymbol = arg.SpecialType == SpecialType.None ? arg as INamedTypeSymbol : null;
                    elementName = scalarName;
                    return ReturnShape.TaskScalar;
                }
                if (typeName is WellKnownTypeNames.ValueTaskOfTResult or WellKnownTypeNames.ValueTaskOfT)
                {
                    if (IsDisallowedReturnType(arg))
                    {
                        return null;
                    }
                    if (IsReaderType(arg))
                    {
                        scalarName = arg.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                        return ReturnShape.ValueTaskReader;
                    }
                    if (IsListLike(arg, out elementName, out elementSymbol))
                    {
                        return ReturnShape.TaskList;
                    }
                    scalarName = arg.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    // TaskScalar 分岐と同じ：プリミティブは elementSymbol を null に保ち SDA0301 へ揃える。
                    // Same as the TaskScalar branch: primitives keep elementSymbol null and align on SDA0301.
                    elementSymbol = arg.SpecialType == SpecialType.None ? arg as INamedTypeSymbol : null;
                    elementName = scalarName;
                    return ReturnShape.ValueTaskScalar;
                }
                if (typeName == WellKnownTypeNames.AsyncEnumerableOfT)
                {
                    elementName = arg.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    elementSymbol = arg as INamedTypeSymbol;
                    return ReturnShape.AsyncEnumerable;
                }
                // IEnumerable<T> はイテレータ(Generator が yield return を直接 emit する)。
                // IEnumerable<T> is an iterator (the Generator emits yield return directly).
                if (named.ConstructedFrom.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
                {
                    elementName = arg.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    elementSymbol = arg as INamedTypeSymbol;
                    return elementSymbol is not null ? ReturnShape.IteratorEnumerable : null;
                }
                if (IsListLike(returnType, out elementName, out elementSymbol))
                {
                    return ReturnShape.List;
                }
            }
        }

        // 単純スカラー(int, string 等)、または単一のマップ済みエンティティ(QueryFirstOrDefault → T / T?)。
        // 非プリミティブの名前付き型では Task<T> 分岐と同じ扱いにし、同期の単一 POCO Query が要素 symbol を解決できるようにする
        // (emit 側は Query の ReturnShape.Scalar を既にサポート)。プリミティブスカラー(SpecialType 集合)は
        // elementSymbol を null のままにし、[ExecuteScalar]/スカラーのパスに影響を与えない。
        // Plain scalar (int, string, etc.) or a single mapped entity (QueryFirstOrDefault -> T / T?). For a non-primitive named
        // type, mirror the Task<T> branch so a sync single-POCO Query resolves its element symbol (the emit side already
        // supports ReturnShape.Scalar for Query). Primitive scalars (the SpecialType set) keep elementSymbol null, so [ExecuteScalar]/scalar paths are unaffected.
        scalarName = returnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        if ((returnType.SpecialType == SpecialType.None) && (returnType is INamedTypeSymbol scalarNamed))
        {
            elementSymbol = scalarNamed;
            elementName = scalarName;
        }
        return ReturnShape.Scalar;
    }

    // 戻り値型として恒久的に廃止された型かどうか。
    // Types permanently retired as return types.
    private static bool IsDisallowedReturnType(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol)
        {
            return true;
        }
        if (type.IsAnonymousType)
        {
            return true;
        }
        if ((type is INamedTypeSymbol named) && named.IsGenericType)
        {
            var typeName = named.ConstructedFrom.ToDisplayString();
            if (typeName is WellKnownTypeNames.MemoryOfT
                or WellKnownTypeNames.ReadOnlyMemoryOfT
                or WellKnownTypeNames.ImmutableArrayOfT
                or WellKnownTypeNames.HashSetOfT)
            {
                return true;
            }
            // Tuple / ValueTuple はアリティのサフィックスが付く(System.Tuple<T1>、System.ValueTuple<T1, T2>、…)。
            // Tuple / ValueTuple are arity-suffixed (`System.Tuple<T1>`, `System.ValueTuple<T1, T2>`, ...).
            if (typeName.StartsWith(WellKnownTypeNames.TuplePrefix, StringComparison.Ordinal)
                || typeName.StartsWith(WellKnownTypeNames.ValueTuplePrefix, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsListLike(ITypeSymbol type, out string? elementName, out INamedTypeSymbol? elementSymbol)
    {
        elementName = null;
        elementSymbol = null;
        if (type is not INamedTypeSymbol { IsGenericType: true } named)
        {
            return false;
        }
        var typeName = named.ConstructedFrom.ToDisplayString();
        // BufferList シェイプ — List<T> / IList<T> / IReadOnlyList<T>。IEnumerable<T> は IteratorEnumerable として別扱い。
        // BufferList shape — List<T> / IList<T> / IReadOnlyList<T>. IEnumerable<T> is handled separately as IteratorEnumerable.
        if ((named.ConstructedFrom.SpecialType is SpecialType.System_Collections_Generic_IList_T
                or SpecialType.System_Collections_Generic_IReadOnlyList_T
                or SpecialType.System_Collections_Generic_IReadOnlyCollection_T
                or SpecialType.System_Collections_Generic_ICollection_T)
            || (typeName == WellKnownTypeNames.ListOfT))
        {
            var arg = named.TypeArguments[0];
            elementName = arg.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            elementSymbol = arg as INamedTypeSymbol;
            return elementSymbol is not null;
        }
        return false;
    }

    private static (List<ColumnInfo> Columns, bool UseRecordPrimaryCtor) BuildColumnInfos(
        List<DiagnosticInfo> diagnostics,
        IMethodSymbol method,
        INamedTypeSymbol entity,
        INamedTypeSymbol classSymbol,
        INamedTypeSymbol? profileSymbol,
        NamingConvention naming)
    {
        var scope = new ConverterResolver.Scope(method, classSymbol, profileSymbol);

        // プロパティの [TypeHandler<>] を member → method → class → profile のスコープ鎖で解決・検証し、成功時は reader 側の
        // 束縛(TDb 読み取りメソッド ＋ converter FQN)を組む。無い／無効なときは null を返す。
        // Resolve + validate the [TypeHandler<>] for a property across the member -> method -> class -> profile scope chain
        // and, on success, build the reader-side binding (TDb read method + converter FQN). Returns null when absent/invalid.
        ConverterReadBinding? ResolveConverterBinding(ISymbol member, ITypeSymbol type)
        {
            var converter = ConverterResolver.Resolve(diagnostics, method, member.Name, member.GetAttributes(), type, scope);
            if (converter is null)
            {
                return null;
            }
            var (dbReader, _, _) = ClassifyColumnType(converter.DbType);
            return new ConverterReadBinding(
                converter.ConverterTypeFullName,
                converter.DbType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                dbReader);
        }

        void CheckNonNullableDbNull(ITypeSymbol type, string propName, bool skipNullCheck, ConverterReadBinding? converter)
        {
            // SDA0311: Report non-nullable reference columns that may receive DB NULL.
            // SDA0311: DB NULL を受け取る可能性のある非 null 参照型の列を報告する。
            if ((converter is null) && !skipNullCheck &&
                type.IsReferenceType && (type.NullableAnnotation == NullableAnnotation.NotAnnotated))
            {
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.NonNullableDbNull,
                    method.Locations.FirstOrDefault(),
                    method.Name,
                    propName));
            }
        }

        // primary constructor を持つ record は位置引数の ctor 呼び出し(new T(name: ..., ...))で束縛する。
        // 序数キャッシュとカラム読み取りは primary ctor のパラメータ列(宣言順)から組む。
        // [property: Name(...)] と [property: Ignore] は合成プロパティの属性リストを通って伝わる。
        // A record with a primary constructor binds via a positional ctor invocation (`new T(name: ..., ...)`). The ordinal
        // cache and column reads are built from the primary ctor parameter list (in declaration order); `[property: Name(...)]`
        // and `[property: Ignore]` flow through the synthesized property's attribute list.
        var properties = EntityPropertyHelper.GetInstanceProperties(entity);
        if (entity.IsRecord && entity.TryGetRecordPrimaryConstructor(out var primaryCtor))
        {
            var constructorInfos = new List<ColumnInfo>();
            foreach (var param in primaryCtor.Parameters)
            {
                var parameterTypeName = param.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var property = properties.FirstOrDefault(x => x.Name == param.Name);
                if (property is null)
                {
                    // 対応プロパティの無い主 ctor 引数はマップ不能だが、ctor 呼び出しには引数が必須のため
                    // Ignored エントリとして保持し、行マッパーが default! を渡す（省略すると CS7036 で生成コードが壊れる）。
                    // 宣言既定値を持つ引数は HasDefaultValue で引数自体を省略し、宣言既定値を生かす。
                    // A primary-ctor parameter without a matching property cannot be mapped, but the ctor call still
                    // requires the argument: keep an Ignored entry so the row mapper passes default! (omitting it
                    // would break the generated code with CS7036). A parameter with a declared default value sets
                    // HasDefaultValue so the argument is omitted entirely and the declared default applies.
                    constructorInfos.Add(new ColumnInfo(CSharpIdentifier.Escape(param.Name), param.Name, parameterTypeName, null, null, Ignored: true, HasDefaultValue: param.HasExplicitDefaultValue));
                    continue;
                }
                var propertyAttributes = property.GetAttributes();
                var (column, _, _, _, isIgnored) = ColumnAttributeHelper.Read(property, naming);
                if (isIgnored)
                {
                    // [property: Ignore] の位置引数も同様に Ignored エントリとして保持する（default! を渡す。
                    // 宣言既定値があれば引数省略）。
                    // A positional parameter with [property: Ignore] is likewise kept as an Ignored entry (default!
                    // is passed; with a declared default value the argument is omitted).
                    constructorInfos.Add(new ColumnInfo(CSharpIdentifier.Escape(param.Name), column, parameterTypeName, null, null, Ignored: true, HasDefaultValue: param.HasExplicitDefaultValue));
                    continue;
                }
                var typeName = parameterTypeName;
                var (typedReader, enumCast, enumUnderlyingCast) = ClassifyColumnType(param.Type);
                var skipNullCheck = propertyAttributes.Any(x => x.AttributeClass?.ToDisplayString() == NotNullColumnAttributeName)
                    || param.GetAttributes().Any(x => x.AttributeClass?.ToDisplayString() == NotNullColumnAttributeName);
                var converter = ResolveConverterBinding(property, param.Type);
                CheckNonNullableDbNull(param.Type, param.Name, skipNullCheck, converter);
                constructorInfos.Add(new ColumnInfo(CSharpIdentifier.Escape(param.Name), column, typeName, typedReader, enumCast, skipNullCheck, converter, enumUnderlyingCast));
            }
            // 主 ctor 外（非位置）の required メンバはマップ対象外だが、初期化子で設定しないと生成コードが
            // CS9035 で壊れるため、Ignored + RequiresInitOnlySet エントリとして保持し行マッパーが default! を設定する。
            // A required member outside the primary ctor (non-positional) is not mapped, but the generated code
            // breaks with CS9035 unless the initializer sets it: keep an Ignored + RequiresInitOnlySet entry so
            // the row mapper assigns default!.
            foreach (var property in properties)
            {
                if (!property.IsRequired || primaryCtor.Parameters.Any(x => x.Name == property.Name))
                {
                    continue;
                }
                constructorInfos.Add(BuildUnmappedRequiredColumn(property));
            }
            return (constructorInfos, true);
        }

        var infos = new List<ColumnInfo>();
        foreach (var property in properties)
        {
            if ((property.DeclaredAccessibility != Accessibility.Public) || property.IsStatic || (property.SetMethod is null) ||
                !IsWritable(property.SetMethod, method.ContainingAssembly) || IsObsoleteError(property))
            {
                // 非 public の required メンバはマップしないが、初期化子で default! を設定しないと生成コードが
                // CS9035 で壊れる（required は包含型と同等以上の可視性が言語規則で保証されるため、同一アセンブリの
                // 生成コードから常に設定できる）。
                // A non-public required member is not mapped, but the generated code breaks with CS9035 unless the
                // initializer sets default! (required members are at least as visible as their containing type, so
                // the generated code in the same assembly can always assign them).
                if (property.IsRequired)
                {
                    infos.Add(BuildUnmappedRequiredColumn(property));
                }
                continue;
            }
            var propertyAttributes = property.GetAttributes();
            var (column, _, _, _, isIgnored) = ColumnAttributeHelper.Read(property, naming);
            // [Ignore] は現在どこでも「除外」を意味する。ただし required メンバは設定しないと CS9035 になるため
            // default! の設定だけは行う。
            // [Ignore] now means exclude everywhere; a required member still receives default! (CS9035 otherwise).
            if (isIgnored)
            {
                if (property.IsRequired)
                {
                    infos.Add(BuildUnmappedRequiredColumn(property));
                }
                continue;
            }
            var name = property.Name;
            var typeName = property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var (typedReader, enumCast, enumUnderlyingCast) = ClassifyColumnType(property.Type);
            var skipNullCheck = propertyAttributes.Any(x => x.AttributeClass?.ToDisplayString() == NotNullColumnAttributeName);
            var converter = ResolveConverterBinding(property, property.Type);
            CheckNonNullableDbNull(property.Type, name, skipNullCheck, converter);
            // init-only / required プロパティはオブジェクト初期化子内でしか設定できないため、行マッパーは
            // `new T { ... }` 側で設定する（欠落列は default(プロパティ型)。settable プロパティの「設定しない」とは異なる）。
            // An init-only / required property can only be set inside an object initializer, so the row mapper
            // assigns it in `new T { ... }` (an absent column receives a property-typed default, unlike plain settable properties).
            var requiresInitOnlySet = property.SetMethod.IsInitOnly || property.IsRequired;
            infos.Add(new ColumnInfo(CSharpIdentifier.Escape(name), column, typeName, typedReader, enumCast, skipNullCheck, converter, enumUnderlyingCast, requiresInitOnlySet));
        }
        return (infos, false);
    }

    private static Func<int, LocationInfo?>? CreateSqlOffsetLocationFactory(ExpressionSyntax? argumentExpression)
    {
        // Map SQL offsets to source positions; unsupported literals fall back to the attribute.
        // SQL 内の位置をソース位置に対応付け、未対応のリテラルは属性位置に戻す。
        if (argumentExpression is not LiteralExpressionSyntax literal)
        {
            return null;
        }
        var token = literal.Token;
        var tree = token.SyntaxTree;
        if (tree is null)
        {
            return null;
        }
        var value = token.ValueText;
        var map = new int[value.Length + 1];
        if (!TryBuildOffsetMap(token, token.Text, value, map))
        {
            return null;
        }
        var spanStart = token.SpanStart;
        return offset =>
        {
            var index = offset < 0 ? 0 : offset > value.Length ? value.Length : offset;
            return LocationInfo.CreateFrom(Location.Create(tree, new TextSpan(spanStart + map[index], 1)));
        };
    }

    private static bool TryBuildOffsetMap(SyntaxToken token, string text, string value, int[] map)
    {
        // Match SQL characters to their source offsets, rejecting unexpected representations.
        // SQL の各文字をソース位置に対応付け、想定外の表現は除外する。
        if (token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken) || token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken))
        {
            return TryBuildRawOffsetMap(text, value, map);
        }
        if (!token.IsKind(SyntaxKind.StringLiteralToken))
        {
            return false;
        }
        if (text.StartsWith("@\"", StringComparison.Ordinal))
        {
            // verbatim: "" が " の 1 文字になる以外は 1:1。
            // verbatim: 1:1 except "" collapsing to a single quote.
            var sourceIndex = 2;
            for (var valueIndex = 0; valueIndex < value.Length; valueIndex++)
            {
                map[valueIndex] = sourceIndex;
                if ((text[sourceIndex] == '"') && (sourceIndex + 1 < text.Length) && (text[sourceIndex + 1] == '"'))
                {
                    sourceIndex += 2;
                }
                else
                {
                    if (text[sourceIndex] != value[valueIndex])
                    {
                        return false;
                    }
                    sourceIndex++;
                }
            }
            map[value.Length] = sourceIndex;
            return true;
        }
        // 通常リテラル: 主要エスケープを復号しながら進める(未知のエスケープは false)。
        // Regular literal: walk while decoding the common escapes (unknown escapes return false).
        var s = 1;
        var v = 0;
        while (v < value.Length)
        {
            map[v] = s;
            if (text[s] != '\\')
            {
                if (text[s] != value[v])
                {
                    return false;
                }
                s++;
                v++;
                continue;
            }
            var escape = text[s + 1];
            switch (escape)
            {
                case 'u':
                    s += 6;
                    v++;
                    break;
                case 'U':
                    // 基本多言語面外はサロゲート対で value 2 文字を消費する。
                    // Outside the BMP a surrogate pair consumes two value characters.
                    if (v + 1 < map.Length)
                    {
                        map[v + 1] = s;
                    }
                    s += 10;
                    v += 2;
                    break;
                case 'x':
                    var hexLength = 0;
                    while ((hexLength < 4) && (s + 2 + hexLength < text.Length) && Uri.IsHexDigit(text[s + 2 + hexLength]))
                    {
                        hexLength++;
                    }
                    s += 2 + hexLength;
                    v++;
                    break;
                case '\\':
                case '"':
                case '\'':
                case '0':
                case 'a':
                case 'b':
                case 'e':
                case 'f':
                case 'n':
                case 'r':
                case 't':
                case 'v':
                    s += 2;
                    v++;
                    break;
                default:
                    return false;
            }
        }
        map[value.Length] = s;
        return true;
    }

    private static bool TryBuildRawOffsetMap(string text, string value, int[] map)
    {
        // Match raw literal content to source offsets, accounting for multiline indentation.
        // raw リテラルの内容を、複数行のインデントを考慮してソース位置に対応付ける。
        var quoteCount = 0;
        while ((quoteCount < text.Length) && (text[quoteCount] == '"'))
        {
            quoteCount++;
        }
        var firstNewline = text.IndexOf('\n');
        if (firstNewline < 0)
        {
            // 単一行 raw: value はソース内容と完全一致。
            // Single-line raw: the value matches the source content verbatim.
            for (var valueIndex = 0; valueIndex <= value.Length; valueIndex++)
            {
                map[valueIndex] = quoteCount + valueIndex;
            }
            return true;
        }
        var bodyStart = firstNewline + 1;
        var lastNewline = text.LastIndexOf('\n');
        var closeLineStart = lastNewline + 1;
        var indent = 0;
        while ((closeLineStart + indent < text.Length) && ((text[closeLineStart + indent] == ' ') || (text[closeLineStart + indent] == '\t')))
        {
            indent++;
        }
        var s = bodyStart;
        var v = 0;
        while (v < value.Length)
        {
            // 行頭のインデントを飛ばす(空行・短い行は改行の手前まで)。
            // Skip the per-line indentation (empty/short lines stop before the newline).
            var skipped = 0;
            while ((skipped < indent) && (s < text.Length) && (text[s] != '\n') && (text[s] != '\r'))
            {
                s++;
                skipped++;
            }
            var advanced = false;
            while ((v < value.Length) && (s < text.Length))
            {
                map[v] = s;
                if (text[s] != value[v])
                {
                    return false;
                }
                var character = text[s];
                s++;
                v++;
                advanced = true;
                if (character == '\n')
                {
                    break;
                }
            }
            if (!advanced)
            {
                return false;
            }
        }
        map[value.Length] = s;
        return true;
    }

    // マップ対象外だが設定必須の required メンバ（[Ignore]・非 public・record 非位置）: 序数・読み取りを持たない
    // Ignored + RequiresInitOnlySet エントリで、行マッパーが初期化子内で default! を設定する（CS9035 回避）。
    // A required member excluded from mapping ([Ignore] / non-public / record non-positional): an Ignored +
    // RequiresInitOnlySet entry with no ordinal or read; the row mapper assigns default! inside the initializer
    // (avoiding CS9035).
    private static ColumnInfo BuildUnmappedRequiredColumn(IPropertySymbol property) =>
        new(
            property.Name,
            property.Name,
            property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            null,
            null,
            RequiresInitOnlySet: true,
            Ignored: true);

    private static (string? TypedReader, string? EnumCastFullName, string? EnumUnderlyingCast) ClassifyColumnType(ITypeSymbol propertyType)
    {
        // Select a typed reader and any required enum casts; other types use the generic reader.
        // 型別リーダーと必要な enum キャストを選び、それ以外は汎用リーダーを使う。
        var underlying = propertyType;
        if ((propertyType is INamedTypeSymbol namedTypeSymbol) && namedTypeSymbol.IsGenericType &&
            (namedTypeSymbol.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T))
        {
            underlying = namedTypeSymbol.TypeArguments[0];
        }

        // Enum：同サイズの符号付きプリミティブを読んでから enum へキャストし直す。DbDataReader には GetSByte /
        // GetUInt16/32/64 が無いので、符号無し(および sbyte)の基底型は符号付きの相方を読み、符号無し/sbyte 基底への
        // ビット保存の中間キャストを挟む — 例 (MyEnum)(uint)reader.GetInt32(ordinal) — ことでボクシングを伴う GetValue<T> パスを避ける。
        // Enum: read the same-size signed primitive then cast back to the enum. DbDataReader exposes no GetSByte /
        // GetUInt16/32/64, so unsigned (and sbyte) underlyings read the signed counterpart and add an intermediate
        // bit-preserving cast to the unsigned/sbyte underlying — e.g. (MyEnum)(uint)reader.GetInt32(ordinal) — avoiding the boxing GetValue<T> path.
        if ((underlying is INamedTypeSymbol enumSymbol) && (enumSymbol.TypeKind == TypeKind.Enum))
        {
            var underlyingTyped = enumSymbol.EnumUnderlyingType?.SpecialType switch
            {
                SpecialType.System_Byte or SpecialType.System_SByte => "GetByte",
                SpecialType.System_Int16 or SpecialType.System_UInt16 => "GetInt16",
                SpecialType.System_Int32 or SpecialType.System_UInt32 => "GetInt32",
                SpecialType.System_Int64 or SpecialType.System_UInt64 => "GetInt64",
                _ => null
            };
            // 符号無し / sbyte 基底向けのビット保存中間キャスト(reader は符号付きの相方を返す)。符号付き基底では null(中間キャスト不要)。
            // Intermediate bit-preserving cast for unsigned / sbyte underlyings (the reader returns the signed counterpart). null for signed underlyings (no intermediate cast needed).
            var underlyingCast = enumSymbol.EnumUnderlyingType?.SpecialType switch
            {
                SpecialType.System_SByte => "sbyte",
                SpecialType.System_UInt16 => "ushort",
                SpecialType.System_UInt32 => "uint",
                SpecialType.System_UInt64 => "ulong",
                _ => null
            };
            if (underlyingTyped is null)
            {
                return (null, null, null);
            }
            var enumName = enumSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            return (underlyingTyped, enumName, underlyingCast);
        }

        var typed = underlying.SpecialType switch
        {
            SpecialType.System_Boolean => "GetBoolean",
            SpecialType.System_Byte => "GetByte",
            SpecialType.System_Int16 => "GetInt16",
            SpecialType.System_Int32 => "GetInt32",
            SpecialType.System_Int64 => "GetInt64",
            SpecialType.System_Single => "GetFloat",
            SpecialType.System_Double => "GetDouble",
            SpecialType.System_Decimal => "GetDecimal",
            SpecialType.System_String => "GetString",
            SpecialType.System_DateTime => "GetDateTime",
            _ => null
        };

        if ((typed is null) && (underlying.ToDisplayString() == WellKnownTypeNames.Guid))
        {
            typed = "GetGuid";
        }

        return (typed, null, null);
    }

    private static bool IsPocoParameter(ITypeSymbol type)
    {
        // Expand user-defined objects with readable public properties as POCO parameters.
        // 読み取り可能な public プロパティを持つユーザー定義型を POCO 引数として展開する。
        if (type is not INamedTypeSymbol { TypeKind: (TypeKind.Class or TypeKind.Struct) } namedTypeSymbol)
        {
            return false;
        }
        if (namedTypeSymbol.SpecialType != SpecialType.None)
        {
            return false;   // string / decimal / DateTime / primitives / object
        }
        if (namedTypeSymbol.InheritsFrom(WellKnownTypeNames.DbConnection) || namedTypeSymbol.InheritsFrom(WellKnownTypeNames.DbTransaction) || (namedTypeSymbol.ToDisplayString() == WellKnownTypeNames.CancellationToken))
        {
            return false;
        }
        var ns = namedTypeSymbol.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        if ((ns == "System") || ns.StartsWith("System.", StringComparison.Ordinal))
        {
            return false;   // Guid / DateTimeOffset / TimeSpan / Nullable<T> など BCL の値型
        }
        return EntityPropertyHelper.GetInstanceProperties(namedTypeSymbol)
            .Any(static x => (x.DeclaredAccessibility == Accessibility.Public) && (x.GetMethod is not null));
    }

    private static string? InferDbTypeExpression(ITypeSymbol type)
    {
        // Infer a concrete DbType for output parameters to avoid SQL Server's sql_variant fallback.
        // SQL Server の sql_variant を避けるため、出力パラメータの具体的な DbType を推論する。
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

    private static List<PocoBindProperty> BuildPocoProperties(
        List<DiagnosticInfo> diagnostics,
        IMethodSymbol method,
        INamedTypeSymbol classSymbol,
        INamedTypeSymbol? profileSymbol,
        INamedTypeSymbol pocoType,
        string argName,
        NamingConvention naming)
    {
        // Expand readable POCO properties into parameter bindings using their attributes.
        // POCO の読み取り可能なプロパティを、属性に従ってパラメータ束縛に展開する。
        var scope = new ConverterResolver.Scope(method, classSymbol, profileSymbol);
        var list = new List<PocoBindProperty>();
        foreach (var property in EntityPropertyHelper.GetInstanceProperties(pocoType))
        {
            if ((property.DeclaredAccessibility != Accessibility.Public) || (property.GetMethod is null) || IsObsoleteError(property))
            {
                continue;
            }
            if (property.GetAttributes().Any(x => x.AttributeClass?.ToDisplayString() == IgnoreAttributeName))
            {
                continue;
            }

            string? dbTypeExpression = null;
            int? size = null;
            var direction = ParameterDirectionType.Input;
            string? paramName = null;
            foreach (var attribute in property.GetAttributes())
            {
                var attributeName = attribute.AttributeClass?.ToDisplayString();
                if ((attributeName == NameAttributeName) && (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is string name) && !String.IsNullOrEmpty(name))
                {
                    paramName = name;
                }
                else if ((attributeName == DbTypeAttributeName) && (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is int dbTypeValue))
                {
                    if (EnumValueHelper.IsDefined(attribute.ConstructorArguments[0]))
                    {
                        dbTypeExpression = $"(global::System.Data.DbType){dbTypeValue}";
                    }
                    else
                    {
                        ReportUndefinedEnumValue(diagnostics, attribute, "DbType", attribute.ConstructorArguments[0], property.Locations.FirstOrDefault());
                    }
                }
                else if (attributeName == AnsiStringAttributeName)
                {
                    dbTypeExpression ??= "global::System.Data.DbType.AnsiString";
                }
                else if ((attributeName == SqlSizeAttributeName) && (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is int sizeValue))
                {
                    size = sizeValue;
                }
                else if ((attributeName == DirectionAttributeName) && (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is int directionValue))
                {
                    if (!EnumValueHelper.IsDefined(attribute.ConstructorArguments[0]))
                    {
                        ReportUndefinedEnumValue(diagnostics, attribute, "Direction", attribute.ConstructorArguments[0], property.Locations.FirstOrDefault());
                        continue;
                    }

                    direction = (ParameterDirection)directionValue switch
                    {
                        ParameterDirection.Output => ParameterDirectionType.Output,
                        ParameterDirection.InputOutput => ParameterDirectionType.InputOutput,
                        _ => ParameterDirectionType.Input
                    };
                }
            }

            // プロパティ(または method/class/profile スコープ)の [TypeHandler<>] が値を変換する：入力は ToDb 経由、
            // OUT は TDb として読んでから FromDb。DB パラメータの DbType は CLR プロパティ型ではなく TDb が決める。
            // A [TypeHandler<>] on the property (or method/class/profile scope) converts the value: input via ToDb, OUT
            // read as TDb then FromDb. The DB parameter's DbType is then governed by TDb, not the CLR property type.
            string? converterName = null;
            string? converterDbTypeName = null;
            string? converterClrTypeName = null;
            ITypeSymbol? converterDbType = null;
            var converterNullable = false;
            if (ConverterResolver.Resolve(diagnostics, method, property.Name, property.GetAttributes(), property.Type, scope) is { } converter)
            {
                converterName = converter.ConverterTypeFullName;
                converterDbType = converter.DbType;
                converterDbTypeName = converter.DbType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                converterClrTypeName = converter.ClrType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                converterNullable = (property.Type is INamedTypeSymbol namedType) && namedType.IsGenericType &&
                    (namedType.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T);
            }

            // OUT / InputOutput は具体的な DbType を必要とする(InferDbTypeExpression 参照)。converter があれば TDb(DB 側の型)から、
            // 無ければ CLR プロパティ型から推論する。
            // OUT / InputOutput need a concrete DbType (see InferDbTypeExpression); with a converter it is inferred from TDb (the DB-side type), otherwise from the CLR property type.
            if ((dbTypeExpression is null) && (direction != ParameterDirectionType.Input))
            {
                dbTypeExpression = InferDbTypeExpression(converterDbType ?? property.Type);
            }

            var enumUnderlying = property.Type.GetEnumUnderlyingType();
            var enumUnderlyingName = enumUnderlying?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var isNullableEnumProperty = (enumUnderlying is not null) && (property.Type is INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T });
            list.Add(new PocoBindProperty(
                property.Name,
                paramName ?? NameConverter.Convert(property.Name, naming),
                property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                direction,
                dbTypeExpression,
                size,
                enumUnderlyingName,
                isNullableEnumProperty,
                $"__op_{argName}_{property.Name}",
                converterName,
                converterDbTypeName,
                converterClrTypeName,
                converterNullable));
        }
        return list;
    }

    // POCO 引数が寄与する OUT/InputOutput 束縛(書き戻し先 = {argName}.{property})。
    // The OUT/InputOutput bindings contributed by POCO arguments (writeback target = {argName}.{property}).
    private static IEnumerable<OutputBinding> PocoOutputBindings(IEnumerable<ParameterModel> parameters) =>
        parameters
            .Where(static x => x.PocoProperties is not null)
            .SelectMany(static x => x.PocoProperties!.Value
                .Where(static pp => pp.Direction != ParameterDirectionType.Input)
                .Select(pp => new OutputBinding(
                    pp.ParamName,
                    pp.HandleName,
                    $"{CSharpIdentifier.Escape(x.Name)}.{CSharpIdentifier.Escape(pp.PropertyName)}",
                    // converter があれば OUT 値は TDb として読む(その後 FromDb)。無ければ TClr として読む。
                    // With a converter the OUT value is read as TDb (then FromDb); otherwise as TClr.
                    pp.ConverterTypeFullName is null ? pp.TypeFullName : pp.ConverterDbTypeFullName!,
                    pp.ConverterTypeFullName)));

    private static bool HasDataMethodAttribute(IMethodSymbol method)
    {
        // SDA0101: Identify attributes that require a partial data method.
        // SDA0101: partial データメソッドを必要とする属性を判定する。
        foreach (var attribute in method.GetAttributes())
        {
            var name = attribute.AttributeClass?.ToDisplayString();
            if (name is ExecuteAttributeName or ExecuteScalarAttributeName or ExecuteReaderAttributeName
                or QueryAttributeName or QueryFirstAttributeName or QueryFirstOrDefaultAttributeName or DirectSqlAttributeName
                or ProcedureAttributeName or SqlAttributeName)
            {
                return true;
            }
            if (IsQueryBuilderAttribute(attribute.AttributeClass))
            {
                return true;
            }
        }
        return false;
    }

    private static string ReadIdentifier(string text)
    {
        var start = CountVerbatim(text, 0);
        var end = start;
        while ((end < text.Length) && (Char.IsLetterOrDigit(text[end]) || (text[end] == '_')))
        {
            end++;
        }
        return (end > start) && !Char.IsDigit(text[start]) ? text[start..end] : string.Empty;
    }

    private static int CountVerbatim(string text, int index) =>
        (index < text.Length) && (text[index] == '@') ? 1 : 0;

    private static string TrimVerbatim(string name) =>
        name.StartsWith("@", StringComparison.Ordinal) ? name[1..] : name;

    private static bool IsQueryBuilderAttribute(INamedTypeSymbol? attributeClass)
    {
        // Recognize built-in and custom query builder attributes.
        // 組み込みおよび独自のクエリビルダー属性を判定する。
        for (var current = attributeClass; current is not null; current = current.BaseType)
        {
            if (current.ToDisplayString() == QueryBuilderAttributeName)
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsAsyncShape(ReturnShape shape) =>
        shape is ReturnShape.Task or ReturnShape.TaskScalar or ReturnShape.TaskList
          or ReturnShape.ValueTask or ReturnShape.ValueTaskScalar or ReturnShape.AsyncEnumerable
          or ReturnShape.TaskReader or ReturnShape.ValueTaskReader;

    private static bool IsReaderShape(ReturnShape shape) =>
        shape is ReturnShape.Reader or ReturnShape.TaskReader or ReturnShape.ValueTaskReader;
    //--------------------------------------------------------------------------------
    // 2-way SQL のトークナイズ＋ emit。
    // 2-way SQL tokenization + emit.
    //--------------------------------------------------------------------------------

    private static (string Code, string? StaticSqlText, string? StaticParameterCode, IReadOnlyList<OutputBinding> OutputBindings, IReadOnlyList<UsingDirective> Usings) BuildSqlEmitCode(
        List<DiagnosticInfo> diagnostics,
        List<PendingReference> pendingReferences,
        List<ImplicitBinding> implicitBindings,
        string methodName,
        LocationInfo? location,
        IReadOnlyList<ParameterModel> parameters,
        string sql,
        char bindMarker,
        Func<int, LocationInfo?>? offsetLocation = null)
    {
        if (String.IsNullOrWhiteSpace(sql))
        {
            diagnostics.Add(new DiagnosticInfo(Diagnostics.SqlEmpty, location, methodName));
            return (string.Empty, null, null, Array.Empty<OutputBinding>(), Array.Empty<UsingDirective>());
        }

        IReadOnlyList<NodeBase> nodes;
        IReadOnlyList<string> unknownPragmas;
        try
        {
            var tokenizer = new SqlTokenizer(sql);
            var tokens = tokenizer.Tokenize();
            var normalized = SqlTokenNormalizer.Normalize(tokens);
            var builder = new NodeBuilder(normalized);
            nodes = builder.Build();
            unknownPragmas = builder.UnknownPragmas;
        }
        catch (SqlTokenizerException ex)
        {
            var descriptor = ex.Error switch
            {
                SqlTokenizerError.CommentNotClosed => Diagnostics.SqlCommentNotClosed,
                SqlTokenizerError.QuoteNotClosed => Diagnostics.SqlQuoteNotClosed,
                _ => Diagnostics.SqlTokenizeFailed
            };
            string[] args = ex.Error == SqlTokenizerError.Unknown
                ? [methodName, ex.Message]
                : [methodName];
            // [Sql] インラインではエラー位置(SQL 内オフセット)をリテラル内のソース位置へ割り出す
            // (割り出せない形は属性引数全体へフォールバック)。ファイル方式は従来どおりメソッド位置。
            // For [Sql] inline SQL, map the error offset inside the SQL text to the exact source position
            // inside the literal (unmappable forms fall back to the whole attribute argument); the
            // file-based path keeps the method location.
            var errorLocation = ex.Position >= 0 ? offsetLocation?.Invoke(ex.Position) ?? location : location;
            diagnostics.Add(new DiagnosticInfo(descriptor, errorLocation, args));
            return (string.Empty, null, null, Array.Empty<OutputBinding>(), Array.Empty<UsingDirective>());
        }

        // SDA0504: 解析後も残った未知のプラグマ '/*!xxx */' を報告する。
        // SDA0504: report any unknown pragmas '/*!xxx */' that survived parsing.
        foreach (var pragmaName in unknownPragmas)
        {
            diagnostics.Add(new DiagnosticInfo(
                Diagnostics.SqlUnknownPragma,
                location,
                methodName,
                pragmaName));
        }

        // SDA0505 / SDA0506: Report unbalanced code blocks before emitting invalid C#.
        // SDA0505 / SDA0506: 不正な C# を出力する前にコードブロックの括弧の不一致を報告する。
        switch (NodeBuilder.CheckBraceBalance(nodes))
        {
            case NodeBuilder.BraceBalance.UnclosedBlock:
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.SqlCodeBlockBraceUnclosed, location, methodName));
                return (string.Empty, null, null, Array.Empty<OutputBinding>(), Array.Empty<UsingDirective>());
            case NodeBuilder.BraceBalance.ExtraClose:
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.SqlCodeBlockBraceExtraClose, location, methodName));
                return (string.Empty, null, null, Array.Empty<OutputBinding>(), Array.Empty<UsingDirective>());
        }

        // /*!helper */ と /*!using */ プラグマを抽出する(UsingNode はファイルヘッダ出力時に集約)。
        // 存在検証は行わない(SDA0186/0187 は廃止)— 無効な namespace/型は生成された using 行で C# エラーとして表面化する。
        // Extract /*!helper */ and /*!using */ pragmas (UsingNodes are aggregated at file-header emission). Existence is
        // NOT validated (SDA0186/0187 retired) — an invalid namespace/type surfaces as a C# error on the generated `using` line.
        var usings = new List<UsingDirective>();
        foreach (var node in nodes)
        {
            if (node is UsingNode un)
            {
                usings.Add(new UsingDirective(un.IsStatic, un.Name));
            }
        }

        var known = new HashSet<string>(parameters.Where(x => !x.IsCancellationToken).Select(x => x.Name), StringComparer.Ordinal);
        foreach (var parameter in parameters.Where(static x => !x.IsCancellationToken))
        {
            known.Add("@" + parameter.Name);
        }
        var ambiguousNames = new HashSet<string>(StringComparer.Ordinal);
        nodes = BindImplicitProperties(nodes, parameters, known, implicitBindings, ambiguousNames, location);
        var paramMap = parameters.ToDictionary(x => x.Name, x => x, StringComparer.Ordinal);
        var result = NodeEmitter.Emit(
            nodes,
            known,
            name =>
            {
                if (!paramMap.TryGetValue(TrimVerbatim(name), out var parameterModel))
                {
                    return null;
                }
                var direction = parameterModel.Direction switch
                {
                    ParameterDirectionType.Output => NodeEmitter.Direction.Output,
                    ParameterDirectionType.InputOutput => NodeEmitter.Direction.InputOutput,
                    ParameterDirectionType.ReturnValue => NodeEmitter.Direction.ReturnValue,
                    _ => NodeEmitter.Direction.Input
                };
                if ((parameterModel.DbTypeExpression is null) && (parameterModel.Size is null) &&
                    (direction == NodeEmitter.Direction.Input) && (parameterModel.EnumUnderlyingFullName is null) &&
                    (parameterModel.ProviderParameterTypeFullName is null) && (parameterModel.ConverterTypeFullName is null))
                {
                    return null;
                }
                return new NodeEmitter.ParameterAttributes
                {
                    DbTypeExpression = parameterModel.DbTypeExpression,
                    Size = parameterModel.Size,
                    Direction = direction,
                    OutputHandleName = direction == NodeEmitter.Direction.Input ? null : $"__op_{parameterModel.Name}",
                    EnumUnderlyingFullName = parameterModel.EnumUnderlyingFullName,
                    IsNullableEnum = parameterModel.IsNullableEnum,
                    ProviderParameterTypeFullName = parameterModel.ProviderParameterTypeFullName,
                    ProviderPropertyName = parameterModel.ProviderPropertyName,
                    ProviderValueExpression = parameterModel.ProviderValueExpression,
                    ConverterTypeFullName = parameterModel.ConverterTypeFullName,
                    ConverterValueIsNullable = parameterModel.ConverterValueIsNullable,
                    ConverterDbTypeFullName = parameterModel.ConverterDbTypeFullName,
                    ConverterClrTypeFullName = parameterModel.ConverterClrTypeFullName
                };
            },
            bindMarker);

        foreach (var undefinedParameter in result.UndefinedParameters.Distinct(StringComparer.Ordinal))
        {
            var root = ReadIdentifier(StringHelper.ExtractRoot(undefinedParameter));
            if ((root.Length > 0) && !known.Contains(root) && !ambiguousNames.Contains(root))
            {
                pendingReferences.Add(new PendingReference(undefinedParameter, root, null, null, location));
            }
        }

        // SDA0508: 引数を根とする /*@ arg.Member */ の最初のメンバーが引数の型で確かめられなければ、出力段で問い合わせる。
        // SDA0508: the first member of /*@ arg.Member */ not settled by the parameter type is looked up at the output stage.
        var pendingMembers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            if (node is not ParameterNode pn)
            {
                continue;
            }
            var dot = pn.Name.IndexOf('.');
            if (dot < 0)
            {
                continue;
            }
            var root = TrimVerbatim(pn.Name[..dot]);
            if (!paramMap.TryGetValue(root, out var paramModel) || (paramModel.TypeFullName == "dynamic"))
            {
                continue;
            }
            var member = ReadIdentifier(pn.Name[(dot + 1)..]);
            if (member.Length == 0)
            {
                continue;
            }
            var isCall = pn.Name.Length > dot + 1 + member.Length + CountVerbatim(pn.Name, dot + 1) &&
                         (pn.Name[dot + 1 + member.Length + CountVerbatim(pn.Name, dot + 1)] == '(');
            if ((isCall || !paramModel.MemberNames.Contains(member)) && pendingMembers.Add(root + "." + member))
            {
                pendingReferences.Add(new PendingReference(member, member, root, paramModel.TypeFullName, location));
            }
        }

        // SDA0510: SQL で参照されないメソッドパラメータ(Info のみ)。
        // SDA0510: a method parameter not referenced in SQL (Info only).
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            switch (node)
            {
                case ParameterNode pn:
                    referenced.Add(TrimVerbatim(StringHelper.ExtractRoot(pn.Name)));
                    break;
                case RawSqlNode rn:
                    referenced.Add(TrimVerbatim(StringHelper.ExtractRoot(rn.Source)));
                    break;
                case CodeNode cn:
                    // ベストエフォート：パラメータ名に一致する単語単位の識別子があればカウントする。
                    // Best-effort: any whole-word identifier matching a parameter name counts.
                    foreach (var parameter in parameters)
                    {
                        if (cn.Code.IndexOf(parameter.Name, StringComparison.Ordinal) >= 0)
                        {
                            referenced.Add(parameter.Name);
                        }
                    }
                    break;
            }
        }
        foreach (var parameter in parameters)
        {
            if (parameter.IsCancellationToken || parameter.IsDbConnection || parameter.IsDbTransaction)
            {
                continue;
            }
            if (!referenced.Contains(parameter.Name))
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.UnusedMethodParameter, location, methodName, parameter.Name));
            }
        }

        var bindings = result.OutputBindings
            .Select(static x => new OutputBinding(x.ParameterName, x.HandleName))
            .ToList();
        return (result.Code, result.StaticSqlText, result.StaticParameterCode, bindings, usings);
    }

    private static IReadOnlyList<NodeBase> BindImplicitProperties(
        IReadOnlyList<NodeBase> nodes,
        IReadOnlyList<ParameterModel> parameters,
        HashSet<string> known,
        List<ImplicitBinding> implicitBindings,
        HashSet<string> ambiguousNames,
        LocationInfo? location)
    {
        if (!parameters.Any(static x => x.ImplicitNames.Count > 0))
        {
            return nodes;
        }

        var recorded = new HashSet<(string Name, string? Member)>();
        var result = new List<NodeBase>(nodes.Count);
        foreach (var node in nodes)
        {
            if ((node is not ParameterNode parameterNode) || !TryReadImplicitName(parameterNode.Name, known, out var name, out var member))
            {
                result.Add(node);
                continue;
            }

            var candidates = parameters
                .Where(x => member is null
                    ? x.ImplicitNames.Contains(name)
                    : x.ImplicitPathNames.Contains(name) && !x.ImplicitStaticMembers.Contains(name + "." + member))
                .Select(static x => x.Name)
                .ToArray();
            if (candidates.Length == 0)
            {
                result.Add(node);
                continue;
            }

            if (recorded.Add((name, member)))
            {
                implicitBindings.Add(new ImplicitBinding(name, member, candidates, location));
            }

            if (candidates.Length == 1)
            {
                result.Add(new ParameterNode(CSharpIdentifier.Escape(candidates[0]) + "." + parameterNode.Name, parameterNode.IsMultiple));
            }
            else
            {
                ambiguousNames.Add(name);
                result.Add(node);
            }
        }
        return result;
    }

    private static bool TryReadImplicitName(string text, HashSet<string> known, out string name, out string? member)
    {
        name = ReadIdentifier(text);
        member = null;
        var verbatim = CountVerbatim(text, 0);
        if ((name.Length == 0) ||
            known.Contains(name) ||
            ((verbatim == 0) && SyntaxFacts.IsReservedKeyword(SyntaxFacts.GetKeywordKind(name))))
        {
            return false;
        }

        var index = SkipWhiteSpace(text, verbatim + name.Length);
        if ((index < text.Length) && (text[index] == '('))
        {
            return false;
        }

        if ((index < text.Length) && (text[index] == '.'))
        {
            member = ReadIdentifier(text[SkipWhiteSpace(text, index + 1)..]);
        }
        return true;
    }

    private static int SkipWhiteSpace(string text, int index)
    {
        while ((index < text.Length) && Char.IsWhiteSpace(text[index]))
        {
            index++;
        }
        return index;
    }
}
