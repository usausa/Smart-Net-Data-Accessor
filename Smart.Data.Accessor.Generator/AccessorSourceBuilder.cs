namespace Smart.Data.Accessor.Generator;

using System.Globalization;
using System.Text;

using Smart.Data.Accessor.Generator.Models;
using Smart.Data.Accessor.Shared.Helpers;

using SourceGenerateHelper;

// 検証済みアクセサモデルから、SQL 実行・パラメータ束縛・結果の変換を行う
// partial クラスの実装コードを生成する。
// Generates partial accessor implementations for SQL execution, parameter binding,
// and result conversion from validated accessor models.
internal static class AccessorSourceBuilder
{
    private static (string Method, string Value) BuildInParameterCall(ParameterModel parameter)
        => parameter.ConverterTypeFullName is { } converter
            ? (CodeExpressionHelper.AddInParameterConverter(converter, parameter.ConverterDbTypeFullName!, parameter.ConverterClrTypeFullName!), CSharpIdentifier.Escape(parameter.Name))
            : ("AddInParameter", BuildParameterValueExpression(parameter));

    private static string BuildParameterValueExpression(ParameterModel parameter)
    {
        // 明示された型ハンドラーを列挙型の既定変換より優先し、nullable 値も扱う。
        // Prefer an explicit type handler over the default enum conversion, including for nullable values.
        var name = CSharpIdentifier.Escape(parameter.Name);
        if (parameter.ConverterTypeFullName is { } converter)
        {
            return parameter.ConverterValueIsNullable
                ? $"({name}.HasValue ? (object?){converter}.ToDb({name}.Value) : null)"
                : $"{converter}.ToDb({name})";
        }
        if (parameter.EnumUnderlyingFullName is null)
        {
            return name;
        }
        return CodeExpressionHelper.EnumCastValue(parameter.EnumUnderlyingFullName, parameter.IsNullableEnum, name);
    }

    private static string BuildPocoValueExpression(string argName, PocoBindProperty property)
    {
        var access = argName + "." + CSharpIdentifier.Escape(property.PropertyName);
        // 引数と同様に、型ハンドラーを列挙型の既定変換より優先する。
        // As with arguments, prefer a type handler over the default enum conversion.
        if (property.ConverterTypeFullName is { } converter)
        {
            return property.ConverterValueIsNullable
                ? $"({access}.HasValue ? (object?){converter}.ToDb({access}.Value) : null)"
                : $"{converter}.ToDb({access})";
        }
        if (property.EnumUnderlyingFullName is null)
        {
            return access;
        }
        return CodeExpressionHelper.EnumCastValue(property.EnumUnderlyingFullName, property.IsNullableEnum, access);
    }

    private static (string Method, string Value) BuildPocoInParameterCall(string argName, PocoBindProperty property)
        => property.ConverterTypeFullName is { } converter
            ? (CodeExpressionHelper.AddInParameterConverter(converter, property.ConverterDbTypeFullName!, property.ConverterClrTypeFullName!), argName + "." + CSharpIdentifier.Escape(property.PropertyName))
            : ("AddInParameter", BuildPocoValueExpression(argName, property));

    private static void EmitPocoPropertyParameter(SourceBuilder builder, char bindMarker, string argName, PocoBindProperty property)
    {
        var paramName = bindMarker + property.ParamName;
        var valueExpression = BuildPocoValueExpression(argName, property);
        var dbTypeExprOrDefault = property.DbTypeExpression ?? "global::System.Data.DbType.Object";
        var sizeArg = property.Size is { } size ? ", " + size.ToString(CultureInfo.InvariantCulture) : string.Empty;

        switch (property.Direction)
        {
            case ParameterDirectionType.Output:
                builder.Indent().Append(property.HandleName)
                    .Append(" = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddOutParameter(__cmd, ")
                    .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(dbTypeExprOrDefault).Append(sizeArg).Append(");").NewLine();
                break;
            case ParameterDirectionType.InputOutput:
                builder.Indent().Append(property.HandleName)
                    .Append(" = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddInOutParameter(__cmd, ")
                    .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(valueExpression).Append(", ").Append(dbTypeExprOrDefault).Append(sizeArg).Append(");").NewLine();
                break;
            default:
                var (pocoMethod, pocoValue) = BuildPocoInParameterCall(argName, property);
                builder.Indent()
                    .Append("global::Smart.Data.Accessor.Helpers.ExecuteHelper.").Append(pocoMethod).Append("(__cmd, ")
                    .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(pocoValue).Append(CodeExpressionHelper.DbTypeSizeArgs(property.DbTypeExpression, property.Size)).Append(");").NewLine();
                break;
        }
    }

    private static string BuildScalarReadExpression(MethodModel method, string executeCall)
    {
        const string convertScalar = "global::Smart.Data.Accessor.Helpers.ExecuteHelper.ConvertScalar<";
        if (method.ScalarConverterTypeFullName is { } converter)
        {
            return $"{converter}.FromDb({convertScalar}{method.ScalarConverterDbTypeFullName}>({executeCall})!)";
        }
        return $"{convertScalar}{method.ScalarTypeFullName}>({executeCall})";
    }
    //--------------------------------------------------------------------------------
    // Emit
    //--------------------------------------------------------------------------------

    internal static string Emit(AccessorModel model, OptionModel? option = null)
    {
        var options = option ?? OptionModel.Default;

        var builder = new SourceBuilder();
        builder.AutoGenerated();
        builder.EnableNullable();
        builder.Indent().Append("#pragma warning disable").NewLine();
        builder.NewLine();

        // 各メソッドのディレクティブを集約し、重複のない using としてファイル先頭に出力する。
        // Aggregate method directives into distinct using declarations at the start of the file.
        var aggregated = model.Methods
            .SelectMany(x => x.Usings)
            .Append(new UsingDirective(true, "global::" + AccessorModelBuilder.ScriptHelperTypeName))
            .Distinct()
            .OrderBy(x => x.IsStatic ? 1 : 0)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .ToList();
        foreach (var usingDirective in aggregated)
        {
            builder.Indent()
                .Append(usingDirective.IsStatic ? "using static " : "using ")
                .Append(usingDirective.Name)
                .Append(";")
                .NewLine();
        }
        builder.NewLine();

        if (!String.IsNullOrEmpty(model.Namespace))
        {
            builder.Namespace(model.Namespace);
            builder.NewLine();
        }
        builder.Indent().Append(model.Accessibility.ToText()).Append(" partial class ").Append(CSharpIdentifier.Escape(model.ClassName)).NewLine();
        builder.BeginScope();
        EmitConstructor(builder, model);

        // 行マッパーを共有したうえで、各メソッドと診断時の代替実装を出力する。
        // Share row mappers, then emit each method and any fallback implementations for diagnostics.
        var (methodMappings, mappingSets) = BuildMethodMappings(model);

        foreach (var set in mappingSets)
        {
            builder.NewLine();
            EmitOrdinalCacheStruct(builder, set.OrdinalsName, set.FromName, set.Template, options.SkipLocalsInit);
            EmitRowMapperMethod(builder, set.OrdinalsName, set.MapperName, set.Template);
        }

        for (var i = 0; i < model.Methods.Count; i++)
        {
            builder.NewLine();
            EmitMethod(builder, model.Methods[i], model.ProviderName, methodMappings[i]);
        }

        foreach (var signature in model.FallbackSignatures)
        {
            builder.NewLine();
            builder.Indent().Append(signature).NewLine();
            builder.BeginScope();
            builder.Indent().Append("throw new global::System.InvalidOperationException();").NewLine();
            builder.EndScope();
        }

        builder.EndScope();
        return builder.ToString();
    }

    // 同じ読み取り方法を持つ Query メソッド間で共有する行マッピングの生成情報。
    // Generation metadata for row mappings shared by query methods with the same read strategy.
    private sealed record MappingSet(string OrdinalsName, string MapperName, string FromName, MethodModel Template);

    private static (MappingSet?[] MethodMappings, List<MappingSet> MappingSets) BuildMethodMappings(AccessorModel model)
    {
        // 同じ型・列・構築方法のマッピングを共有し、生成される型名とメンバー名の衝突を避ける。
        // Share mappings with the same type, columns, and construction path, avoiding generated name collisions.
        var methodMappings = new MappingSet?[model.Methods.Count];
        var mappingSets = new List<MappingSet>();
        var setByKey = new Dictionary<(string ElementType, bool RecordCtor, EquatableArray<ColumnInfo> Columns), MappingSet>();
        var usedGeneratedNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < model.Methods.Count; i++)
        {
            var method = model.Methods[i];
            if ((method.QueryColumns is not { } columns) || (columns.Count == 0))
            {
                continue;
            }
            var key = (method.ElementTypeFullName!, method.UseRecordPrimaryConstructor, columns);
            if (setByKey.TryGetValue(key, out var shared))
            {
                methodMappings[i] = shared;
                continue;
            }
            var shortName = ShortTypeName(method.ElementTypeFullName!);
            var candidate = shortName;
            var suffix = 1;
            string ordinalsName;
            string mapperName;
            while (true)
            {
                ordinalsName = "__" + candidate + "Ordinals";
                mapperName = "__Map" + candidate;
                if (!usedGeneratedNames.Contains(ordinalsName) &&
                    !usedGeneratedNames.Contains(mapperName) &&
                    !ContainsMappedPropertyName(columns, ordinalsName))
                {
                    usedGeneratedNames.Add(ordinalsName);
                    usedGeneratedNames.Add(mapperName);
                    break;
                }
                candidate = shortName + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }
            var set = new MappingSet(ordinalsName, mapperName, UniqueStructMemberName("__From", columns), method);
            setByKey.Add(key, set);
            mappingSets.Add(set);
            methodMappings[i] = set;
        }
        return (methodMappings, mappingSets);
    }

    private static string ShortTypeName(string typeFullName)
    {
        // 型引数や名前空間を除き、生成識別子として使用できる型名を得る。
        // Remove type arguments and namespaces to obtain a name suitable for generated identifiers.
        var sb = new StringBuilder(typeFullName.Length);
        var depth = 0;
        foreach (var character in typeFullName)
        {
            if (character == '<')
            {
                depth++;
            }
            else if (character == '>')
            {
                depth--;
            }
            else if (depth == 0)
            {
                sb.Append(character);
            }
        }
        var stripped = sb.ToString();
        var index = stripped.LastIndexOf('.');
        var name = index >= 0 ? stripped[(index + 1)..] : stripped;
        if (name.StartsWith("global::", StringComparison.Ordinal))
        {
            name = name["global::".Length..];
        }
        sb.Clear();
        foreach (var character in name)
        {
            if (Char.IsLetterOrDigit(character) || (character == '_'))
            {
                sb.Append(character);
            }
        }
        if ((sb.Length == 0) || Char.IsDigit(sb[0]))
        {
            sb.Insert(0, "Entity");
        }
        return sb.ToString();
    }

    private static bool ContainsMappedPropertyName(EquatableArray<ColumnInfo> columns, string name)
    {
        foreach (var column in columns)
        {
            if (!column.Ignored && (column.PropertyName == name))
            {
                return true;
            }
        }
        return false;
    }

    private static string UniqueStructMemberName(string baseName, EquatableArray<ColumnInfo> columns)
    {
        var name = baseName;
        var suffix = 1;
        while (ContainsMappedPropertyName(columns, name))
        {
            name = baseName + suffix.ToString(CultureInfo.InvariantCulture);
            suffix++;
        }
        return name;
    }

    private static void EmitConstructor(SourceBuilder builder, AccessorModel model)
    {
        var hasProvider = model.RequiresConnectionFactory;
        var multiProvider = model.ProviderName is not null;
        var hasInjects = model.Injects.Count > 0;

        if (!hasProvider && !hasInjects)
        {
            builder.Indent().Append("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]").NewLine();
            builder.Indent().Append("internal ").Append(CSharpIdentifier.Escape(model.ClassName)).Append("()").NewLine();
            builder.BeginScope();
            builder.EndScope();
            return;
        }

        // 接続の取得方法と注入依存に応じたフィールドとコンストラクタ引数を用意する。
        // Prepare fields and constructor arguments for the connection strategy and injected dependencies.
        if (hasProvider)
        {
            if (multiProvider)
            {
                builder.Indent().Append("private readonly global::Smart.Data.IDbProviderSelector __providerSelector;").NewLine();
            }
            else
            {
                builder.Indent().Append("private readonly global::Smart.Data.IDbProvider __dbProvider;").NewLine();
            }
        }
        foreach (var inject in model.Injects)
        {
            builder.Indent().Append("private readonly ").Append(inject.TypeFullName).Append(" ").Append(CSharpIdentifier.Escape(inject.Name)).Append(";").NewLine();
        }
        builder.NewLine();

        var ctorParams = new List<string>();
        if (hasProvider)
        {
            ctorParams.Add(multiProvider
                ? "global::Smart.Data.IDbProviderSelector __providerSelector"
                : "global::Smart.Data.IDbProvider __dbProvider");
        }
        foreach (var inject in model.Injects)
        {
            ctorParams.Add($"{inject.TypeFullName} {CSharpIdentifier.Escape(inject.Name)}");
        }

        builder.Indent().Append("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]").NewLine();
        builder.Indent().Append("internal ").Append(CSharpIdentifier.Escape(model.ClassName)).Append("(").Append(String.Join(", ", ctorParams)).Append(")").NewLine();
        builder.BeginScope();

        // 依存の不足は DB 実行時まで遅延させず、アクセサの生成時に検出する。
        // Detect missing dependencies when the accessor is constructed rather than on the first database call.
        var accessorName = String.IsNullOrEmpty(model.Namespace)
            ? model.ClassName
            : model.Namespace + "." + model.ClassName;
        if (hasProvider)
        {
            var providerField = multiProvider ? "__providerSelector" : "__dbProvider";
            var providerType = multiProvider ? "Smart.Data.IDbProviderSelector" : "Smart.Data.IDbProvider";
            builder.Indent()
                .Append("this.").Append(providerField).Append(" = ").Append(providerField)
                .Append(" ?? throw new global::System.ArgumentNullException(nameof(").Append(providerField)
                .Append("), \"DataAccessor '").Append(accessorName).Append("' requires a registered ").Append(providerType).Append(".\");")
                .NewLine();
        }
        foreach (var inject in model.Injects)
        {
            var injectName = CSharpIdentifier.Escape(inject.Name);
            builder.Indent().Append("global::System.ArgumentNullException.ThrowIfNull(").Append(injectName).Append(");").NewLine();
            builder.Indent().Append("this.").Append(injectName).Append(" = ").Append(injectName).Append(";").NewLine();
        }
        builder.EndScope();
    }

    private static bool IsAsyncShape(ReturnShape shape) =>
        shape is ReturnShape.Task or ReturnShape.TaskScalar or ReturnShape.TaskList
          or ReturnShape.ValueTask or ReturnShape.ValueTaskScalar or ReturnShape.AsyncEnumerable
          or ReturnShape.TaskReader or ReturnShape.ValueTaskReader;

    private static bool IsReaderShape(ReturnShape shape) =>
        shape is ReturnShape.Reader or ReturnShape.TaskReader or ReturnShape.ValueTaskReader;

    private static void AppendCodeLines(SourceBuilder builder, string? content)
    {
        if (String.IsNullOrEmpty(content))
        {
            return;
        }
        var start = 0;
        for (var i = 0; i < content!.Length; i++)
        {
            if (content[i] == '\n')
            {
                var lineLen = i - start;
                if (lineLen == 0)
                {
                    builder.NewLine();
                }
                else
                {
                    builder.Indent().Append(content.Substring(start, lineLen)).NewLine();
                }
                start = i + 1;
            }
        }
        if (start < content.Length)
        {
            builder.Indent().Append(content[start..]).NewLine();
        }
    }

    private static void EmitAwaitUsing(SourceBuilder builder, string variable)
    {
        builder.Indent().Append("await using var ").Append(variable).Append("Disposer = global::System.Threading.Tasks.TaskAsyncEnumerableExtensions.ConfigureAwait(").Append(variable).Append(", false);").NewLine();
    }

#pragma warning disable CA1861
    private static void EmitMethod(SourceBuilder builder, MethodModel method, string? providerName, MappingSet? mapping)
    {
        var paramList = String.Join(", ", method.Parameters.Select(x =>
        {
            var modifier = x.RefKind switch
            {
                ParameterRefKind.Out => "out ",
                ParameterRefKind.Ref => "ref ",
                _ => string.Empty
            };
            return $"{modifier}{x.TypeFullName} {x.Name}";
        }));
        var isAsync = IsAsyncShape(method.ReturnShape);
        var isReader = IsReaderShape(method.ReturnShape);
        var asyncKw = isAsync ? "async " : string.Empty;
        if (method.Signature.Length > 0)
        {
            var partialIndex = method.Signature.IndexOf("partial ", StringComparison.Ordinal);
            builder.Indent().Append(isAsync ? method.Signature.Insert(partialIndex, asyncKw) : method.Signature).NewLine();
        }
        else
        {
            builder.Indent()
                .Append(method.Accessibility.ToText()).Append(" ").Append(asyncKw).Append("partial ").Append(method.ReturnTypeFullName).Append(" ")
                .Append(method.Name).Append("(").Append(paramList).Append(")").NewLine();
        }
        builder.BeginScope();

        var cancellation = method.Parameters.FirstOrDefault(x => x.IsCancellationToken);
        var cancellationExpression = cancellation is null ? "default" : CSharpIdentifier.Escape(cancellation.Name);

        // リーダーを返す場合はコマンドと接続の所有権を移すため、通常の自動破棄を使わない。
        // Reader-returning methods transfer command and connection ownership instead of disposing them normally.
        var awaitUsing = isAsync && !isReader;
        var cmdKeyword = isReader || isAsync ? "var" : "using var";
        var ownsConnectionForReader = isReader && (method.ConnectionPattern == ConnectionPattern.None);

        // 引数または注入されたプロバイダーから接続を用意し、実行用コマンドを作る。
        // Prepare a connection from an argument or injected provider and create its command.
        string commandSource;
        switch (method.ConnectionPattern)
        {
            case ConnectionPattern.ConnectionArg:
            {
                var connName = CSharpIdentifier.Escape(method.ConnectionParameterName!);
                if (isReader)
                {
                    builder.Indent().Append("var __wasClosed = (").Append(connName).Append(".State == global::System.Data.ConnectionState.Closed);").NewLine();
                    if (isAsync)
                    {
                        builder.Indent().Append("if (__wasClosed) await ").Append(connName).Append(".OpenAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                    }
                    else
                    {
                        builder.Indent().Append("if (__wasClosed) ").Append(connName).Append(".Open();").NewLine();
                    }
                }
                else if (isAsync)
                {
                    builder.Indent().Append("if (").Append(connName).Append(".State == global::System.Data.ConnectionState.Closed) await ").Append(connName).Append(".OpenAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                }
                else
                {
                    builder.Indent().Append("if (").Append(connName).Append(".State == global::System.Data.ConnectionState.Closed) ").Append(connName).Append(".Open();").NewLine();
                }
                builder.Indent().Append(cmdKeyword).Append(" __cmd = ").Append(connName).Append(".CreateCommand();").NewLine();
                if (awaitUsing)
                {
                    EmitAwaitUsing(builder, "__cmd");
                }
                commandSource = connName;
                break;
            }
            case ConnectionPattern.TransactionArg:
            {
                var txName = CSharpIdentifier.Escape(method.TransactionParameterName!);
                var connectionExpression = $"{txName}.Connection!";
                if (isReader)
                {
                    builder.Indent().Append("var __wasClosed = (").Append(connectionExpression).Append(".State == global::System.Data.ConnectionState.Closed);").NewLine();
                    if (isAsync)
                    {
                        builder.Indent().Append("if (__wasClosed) await ").Append(connectionExpression).Append(".OpenAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                    }
                    else
                    {
                        builder.Indent().Append("if (__wasClosed) ").Append(connectionExpression).Append(".Open();").NewLine();
                    }
                }
                else if (isAsync)
                {
                    builder.Indent().Append("if (").Append(connectionExpression).Append(".State == global::System.Data.ConnectionState.Closed) await ").Append(connectionExpression).Append(".OpenAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                }
                else
                {
                    builder.Indent().Append("if (").Append(connectionExpression).Append(".State == global::System.Data.ConnectionState.Closed) ").Append(connectionExpression).Append(".Open();").NewLine();
                }
                builder.Indent().Append(cmdKeyword).Append(" __cmd = ").Append(connectionExpression).Append(".CreateCommand();").NewLine();
                if (awaitUsing)
                {
                    EmitAwaitUsing(builder, "__cmd");
                }
                builder.Indent().Append("__cmd.Transaction = ").Append(txName).Append(";").NewLine();
                commandSource = connectionExpression;
                break;
            }
            default:
            {
                var providerCallExpression = providerName is null
                    ? "this.__dbProvider.CreateConnection()"
                    : $"this.__providerSelector.GetProvider({CodeExpressionHelper.StringLiteral(providerName)}).CreateConnection()";
                var connKeyword = isReader || isAsync ? "var" : "using var";
                builder.Indent().Append(connKeyword).Append(" __connection = ").Append(providerCallExpression).Append(";").NewLine();
                if (awaitUsing)
                {
                    EmitAwaitUsing(builder, "__connection");
                }
                if (isReader)
                {
                    builder.Indent().Append("global::System.Data.Common.DbCommand? __cmd = null;").NewLine();
                    builder.Indent().Append("try").NewLine();
                    builder.BeginScope();
                }
                if (isAsync)
                {
                    builder.Indent().Append("await __connection.OpenAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                }
                else
                {
                    builder.Indent().Append("__connection.Open();").NewLine();
                }
                if (isReader)
                {
                    builder.Indent().Append("__cmd = __connection.CreateCommand();").NewLine();
                }
                else
                {
                    builder.Indent().Append(cmdKeyword).Append(" __cmd = __connection.CreateCommand();").NewLine();
                    if (awaitUsing)
                    {
                        EmitAwaitUsing(builder, "__cmd");
                    }
                }
                commandSource = "__connection";
                break;
            }
        }
        _ = commandSource;

        if (isReader && !ownsConnectionForReader)
        {
            // リーダーへの所有権移譲前に失敗した場合は、このメソッドでリソースを破棄する。
            // Dispose resources here if execution fails before ownership transfers to the reader.
            builder.Indent().Append("try").NewLine();
            builder.BeginScope();
        }

        if (method.CommandTimeoutSeconds is { } cts)
        {
            builder.Indent().Append("__cmd.CommandTimeout = ").Append(cts.ToString(CultureInfo.InvariantCulture)).Append(";").NewLine();
        }

        // SQL の供給元に応じてコマンドとパラメータを準備する。
        // Prepare the command and parameters according to the SQL source.
        if (method.SqlSource == SqlSource.DirectSql)
        {
            EmitDirectSqlSetup(builder, method);
        }
        else if (method.ProcedureName is not null)
        {
            EmitProcedureSetup(builder, method);
        }
        else if (method.BuilderMethodName is not null)
        {
            builder.Indent().Append("var __context = new global::Smart.Data.Accessor.BuilderContext(__cmd);").NewLine();
            // 値パラメータ＝メソッド引数から DbConnection / DbTransaction / CancellationToken を除いたもの。コア・Builder の両ジェネレータが
            // 同一の除外規則を適用しないと、呼び出しと生成される {Method}__QueryBuilder のシグネチャがずれる。
            // Value parameters = method params excluding DbConnection / DbTransaction / CancellationToken. Both generators
            // must apply the identical exclusion so the call and the generated {Method}__QueryBuilder signature line up.
            var valueArgs = method.Parameters
                .Where(x => !x.IsCancellationToken && !x.IsDbConnection && !x.IsDbTransaction)
                .Select(static x => CSharpIdentifier.Escape(x.Name));
            var args = String.Join(", ", new[] { "ref __context" }.Concat(valueArgs));
            builder.Indent().Append(method.BuilderMethodName).Append("(").Append(args).Append(");").NewLine();
        }
        else
        {
            // OUT / InOut / ReturnValue のパラメータハンドルを先に宣言し、SQL 組み立ての try/finally を抜けた後も参照できるようにする。
            // Pre-declare OUT / InOut / ReturnValue parameter handles so they remain accessible after the SQL-building try/finally block.
            foreach (var binding in method.OutputBindings)
            {
                builder.Indent().Append("global::System.Data.Common.DbParameter ").Append(binding.HandleName).Append(" = null!;").NewLine();
            }

            if (method.StaticSqlText is not null)
            {
                // 静的 SQL の高速経路：動的分岐が無いので StringBuilderPool / try-finally を使わず CommandText リテラルとパラメータ設定を直接出す。
                // Static SQL fast path: with no dynamic branches, emit the literal CommandText and parameter setup directly,
                // without StringBuilderPool / try-finally.
                builder.Indent().Append("__cmd.CommandText = ").Append(CodeExpressionHelper.StringLiteral(method.StaticSqlText)).Append(";").NewLine();
                if (!String.IsNullOrEmpty(method.StaticParameterCode))
                {
                    AppendCodeLines(builder, method.StaticParameterCode);
                }
            }
            else
            {
                // トークン化した 2-way SQL → StringBuilder で組み立てるコードを出す(プールから借り、finally で返す)。
                // Tokenized 2-way SQL → emit StringBuilder build code (rent from the pool, return it in finally).
                builder.Indent().Append("var __sb = global::Smart.Data.Accessor.Helpers.StringBuilderPool.Rent();").NewLine();
                builder.Indent().Append("try").NewLine();
                builder.BeginScope();
                if (!String.IsNullOrEmpty(method.SqlEmitCode))
                {
                    AppendCodeLines(builder, method.SqlEmitCode);
                }
                builder.Indent().Append("__cmd.CommandText = __sb.ToString();").NewLine();
                builder.EndScope();
                builder.Indent().Append("finally").NewLine();
                builder.BeginScope();
                builder.Indent().Append("global::Smart.Data.Accessor.Helpers.StringBuilderPool.Return(__sb);").NewLine();
                builder.EndScope();
            }
        }

        EmitInvocation(builder, method, cancellationExpression, mapping);

        if (isReader)
        {
            builder.EndScope();
            builder.Indent().Append("catch").NewLine();
            builder.BeginScope();
            if (isAsync)
            {
                if (ownsConnectionForReader)
                {
                    builder.Indent().Append("if (__cmd is not null) await __cmd.DisposeAsync().ConfigureAwait(false);").NewLine();
                    builder.Indent().Append("await __connection.DisposeAsync().ConfigureAwait(false);").NewLine();
                }
                else
                {
                    builder.Indent().Append("await __cmd.DisposeAsync().ConfigureAwait(false);").NewLine();
                }
            }
            else
            {
                if (ownsConnectionForReader)
                {
                    builder.Indent().Append("__cmd?.Dispose();").NewLine();
                    builder.Indent().Append("__connection.Dispose();").NewLine();
                }
                else
                {
                    builder.Indent().Append("__cmd.Dispose();").NewLine();
                }
            }
            builder.Indent().Append("throw;").NewLine();
            builder.EndScope();
        }

        builder.EndScope();
    }
#pragma warning restore CA1861

    private static void EmitDirectSqlSetup(SourceBuilder builder, MethodModel method)
    {
        if (method.DirectSqlParameterName is null)
        {
            builder.Indent().Append("// [DirectSql] could not locate a string parameter to use as SQL source.").NewLine();
            return;
        }

        builder.Indent().Append("__cmd.CommandText = ").Append(CSharpIdentifier.Escape(method.DirectSqlParameterName)).Append(";").NewLine();

        // Parameter bindings and output handles.
        // パラメータの束縛と出力値の保持。
        foreach (var binding in method.OutputBindings)
        {
            builder.Indent().Append("global::System.Data.Common.DbParameter ").Append(binding.HandleName).Append(" = null!;").NewLine();
        }

        foreach (var parameter in method.Parameters)
        {
            if (parameter.IsCancellationToken || parameter.IsDbConnection || parameter.IsDbTransaction)
            {
                continue;
            }
            if (parameter.Name == method.DirectSqlParameterName)
            {
                continue;
            }
            if (parameter.PocoProperties is { } pocoProps)
            {
                foreach (var property in pocoProps)
                {
                    EmitPocoPropertyParameter(builder, method.BindMarker, CSharpIdentifier.Escape(parameter.Name), property);
                }
                continue;
            }

            var paramName = method.BindMarker + parameter.Name;
            var dbTypeExprOrDefault = parameter.DbTypeExpression ?? "global::System.Data.DbType.Object";
            var sizeArg = parameter.Size is { } size ? ", " + size.ToString(CultureInfo.InvariantCulture) : string.Empty;
            var hasProvider = parameter.ProviderParameterTypeFullName is not null;

            switch (parameter.Direction)
            {
                case ParameterDirectionType.Output:
                    builder.Indent()
                        .Append("__op_").Append(parameter.Name)
                        .Append(" = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddOutParameter(__cmd, ")
                        .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(dbTypeExprOrDefault).Append(sizeArg).Append(");").NewLine();
                    EmitProviderDbTypeAssignment(builder, parameter, $"__op_{parameter.Name}");
                    break;
                case ParameterDirectionType.InputOutput:
                    builder.Indent()
                        .Append("__op_").Append(parameter.Name)
                        .Append(" = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddInOutParameter(__cmd, ")
                        .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(BuildParameterValueExpression(parameter))
                        .Append(", ").Append(dbTypeExprOrDefault).Append(sizeArg).Append(");").NewLine();
                    EmitProviderDbTypeAssignment(builder, parameter, $"__op_{parameter.Name}");
                    break;
                case ParameterDirectionType.ReturnValue:
                    // SDA0206 は BuildAccessorModel で報告済みなので、ここでは出力しない。
                    // SDA0206 is already reported in BuildAccessorModel; skip emission here.
                    break;
                default:
                    if (hasProvider)
                    {
                        var providerSizeArg = parameter.Size is { } iSz
                            ? ", size: " + iSz.ToString(CultureInfo.InvariantCulture)
                            : string.Empty;
                        var (inMethod, inValue) = BuildInParameterCall(parameter);
                        builder.Indent()
                            .Append("((").Append(parameter.ProviderParameterTypeFullName!)
                            .Append(")global::Smart.Data.Accessor.Helpers.ExecuteHelper.").Append(inMethod).Append("(__cmd, ")
                            .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(inValue).Append(providerSizeArg)
                            .Append(")).").Append(parameter.ProviderPropertyName!).Append(" = ").Append(parameter.ProviderValueExpression!).Append(";").NewLine();
                    }
                    else
                    {
                        var (inMethod, inValue) = BuildInParameterCall(parameter);
                        builder.Indent()
                            .Append("global::Smart.Data.Accessor.Helpers.ExecuteHelper.").Append(inMethod).Append("(__cmd, ")
                            .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(inValue)
                            .Append(CodeExpressionHelper.DbTypeSizeArgs(parameter.DbTypeExpression, parameter.Size)).Append(");").NewLine();
                    }
                    break;
            }
        }
    }

    private static void EmitProviderDbTypeAssignment(SourceBuilder builder, ParameterModel parameter, string handleName)
    {
        if ((parameter.ProviderParameterTypeFullName is null) || (parameter.ProviderPropertyName is null) || (parameter.ProviderValueExpression is null))
        {
            return;
        }
        builder.Indent()
            .Append("((").Append(parameter.ProviderParameterTypeFullName).Append(")").Append(handleName)
            .Append(").").Append(parameter.ProviderPropertyName).Append(" = ").Append(parameter.ProviderValueExpression).Append(";").NewLine();
    }

    private static void EmitProcedureSetup(SourceBuilder builder, MethodModel method)
    {
        var procName = method.ProcedureName!;
        builder.Indent().Append("__cmd.CommandType = global::System.Data.CommandType.StoredProcedure;").NewLine();
        builder.Indent().Append("__cmd.CommandText = ").Append(CodeExpressionHelper.StringLiteral(procName)).Append(";").NewLine();

        // Pre-declare OUT / InOut / ReturnValue parameter handles so they are accessible after Execute.
        foreach (var binding in method.OutputBindings)
        {
            builder.Indent().Append("global::System.Data.Common.DbParameter ").Append(binding.HandleName).Append(" = null!;").NewLine();
        }

        // 各メソッド引数の Add*Parameter を BindMarker ＋ 引数名で出力する。
        // Emit Add*Parameter for each method parameter, using BindMarker + parameter name.
        foreach (var parameter in method.Parameters)
        {
            if (parameter.IsCancellationToken || parameter.IsDbConnection || parameter.IsDbTransaction)
            {
                continue;
            }
            if (parameter.PocoProperties is { } pocoProps)
            {
                // POCO 引数をプロパティ 1 つにつき 1 パラメータへ展開する。
                // Expand the POCO argument into one parameter per property.
                foreach (var property in pocoProps)
                {
                    EmitPocoPropertyParameter(builder, method.BindMarker, CSharpIdentifier.Escape(parameter.Name), property);
                }
                continue;
            }

            var paramName = method.BindMarker + parameter.Name;
            var dbTypeExprOrDefault = parameter.DbTypeExpression ?? "global::System.Data.DbType.Object";
            var sizeArg = parameter.Size is { } size ? ", " + size.ToString(CultureInfo.InvariantCulture) : string.Empty;
            var hasProvider = parameter.ProviderParameterTypeFullName is not null;

            switch (parameter.Direction)
            {
                case ParameterDirectionType.Output:
                    builder.Indent()
                        .Append("__op_").Append(parameter.Name)
                        .Append(" = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddOutParameter(__cmd, ")
                        .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(dbTypeExprOrDefault).Append(sizeArg).Append(");").NewLine();
                    EmitProviderDbTypeAssignment(builder, parameter, $"__op_{parameter.Name}");
                    break;
                case ParameterDirectionType.InputOutput:
                    builder.Indent()
                        .Append("__op_").Append(parameter.Name)
                        .Append(" = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddInOutParameter(__cmd, ")
                        .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(BuildParameterValueExpression(parameter))
                        .Append(", ").Append(dbTypeExprOrDefault).Append(sizeArg).Append(");").NewLine();
                    EmitProviderDbTypeAssignment(builder, parameter, $"__op_{parameter.Name}");
                    break;
                case ParameterDirectionType.ReturnValue:
                    builder.Indent()
                        .Append("__op_").Append(parameter.Name)
                        .Append(" = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddReturnValueParameter(__cmd, ")
                        .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(dbTypeExprOrDefault).Append(");").NewLine();
                    EmitProviderDbTypeAssignment(builder, parameter, $"__op_{parameter.Name}");
                    break;
                default:
                    if (hasProvider)
                    {
                        var providerSizeArg = parameter.Size is { } iSz
                            ? ", size: " + iSz.ToString(CultureInfo.InvariantCulture)
                            : string.Empty;
                        var (inMethod, inValue) = BuildInParameterCall(parameter);
                        builder.Indent()
                            .Append("((").Append(parameter.ProviderParameterTypeFullName!)
                            .Append(")global::Smart.Data.Accessor.Helpers.ExecuteHelper.").Append(inMethod).Append("(__cmd, ")
                            .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(inValue).Append(providerSizeArg)
                            .Append(")).").Append(parameter.ProviderPropertyName!).Append(" = ").Append(parameter.ProviderValueExpression!).Append(";").NewLine();
                    }
                    else
                    {
                        var (inMethod, inValue) = BuildInParameterCall(parameter);
                        builder.Indent()
                            .Append("global::Smart.Data.Accessor.Helpers.ExecuteHelper.").Append(inMethod).Append("(__cmd, ")
                            .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ").Append(inValue)
                            .Append(CodeExpressionHelper.DbTypeSizeArgs(parameter.DbTypeExpression, parameter.Size)).Append(");").NewLine();
                    }
                    break;
            }
        }

        if (method.MapsProcedureReturnValue)
        {
            // ストアドの RETURN 値を捕捉する(メソッドのスカラー戻り値へマップする)。
            // Capture the stored-procedure RETURN value (mapped to the method's scalar return value).
            builder.Indent().Append("var __returnValue = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddReturnValueParameter(__cmd, ")
                .Append(CodeExpressionHelper.StringLiteral(method.BindMarker + "__ReturnValue")).Append(", global::System.Data.DbType.Int32);").NewLine();
        }
    }

    private static void EmitOutputWriteback(SourceBuilder builder, MethodModel method)
    {
        foreach (var binding in method.OutputBindings)
        {
            if (binding.WritebackTarget is { } target)
            {
                builder.Indent().Append(target).Append(" = ");
                if (binding.ConverterTypeFullName is { } converter)
                {
                    builder.Append(converter).Append(".FromDb(global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<")
                        .Append(binding.WritebackTypeFullName!).Append(">(").Append(binding.HandleName).Append(")!)");
                }
                else
                {
                    builder.Append("global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<")
                        .Append(binding.WritebackTypeFullName!).Append(">(").Append(binding.HandleName).Append(")!");
                }
                builder.Append(";").NewLine();
                continue;
            }

            var param = method.Parameters.FirstOrDefault(x => x.Name == binding.ParameterName);
            if ((param is null) || (param.RefKind == ParameterRefKind.None))
            {
                continue;
            }
            builder.Indent()
                .Append(CSharpIdentifier.Escape(binding.ParameterName))
                .Append(" = global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<")
                .Append(param.TypeFullName).Append(">(").Append(binding.HandleName).Append(")!;").NewLine();
        }
    }

    private static void EmitReaderInvocation(SourceBuilder builder, MethodModel method, string cancellationExpression)
    {
        // Preserve the caller's connection state or transfer ownership of a created connection to the reader.
        // 呼び出し元の接続状態を維持するか、生成した接続の所有権をリーダーへ渡す。
        var ownsConnection = method.ConnectionPattern == ConnectionPattern.None;
        var isAsync = method.ReturnShape is ReturnShape.TaskReader or ReturnShape.ValueTaskReader;
        var userBehavior = method.ReaderBehavior is { } behaviorValue ? CommandBehaviorText(behaviorValue) : null;
        var behaviorArg = ownsConnection
            ? userBehavior ?? string.Empty
            : userBehavior is null
                ? "__wasClosed ? global::System.Data.CommandBehavior.CloseConnection : global::System.Data.CommandBehavior.Default"
                : "(__wasClosed ? global::System.Data.CommandBehavior.CloseConnection : global::System.Data.CommandBehavior.Default) | " + userBehavior;

        if (isAsync)
        {
            var asyncArgs = behaviorArg.Length == 0
                ? cancellationExpression
                : behaviorArg + ", " + cancellationExpression;
            builder.Indent().Append("var __reader = await __cmd.ExecuteReaderAsync(").Append(asyncArgs).Append(").ConfigureAwait(false);").NewLine();
            builder.Indent().Append(ownsConnection
                ? "return new global::Smart.Data.Accessor.Helpers.WrappedReader(__cmd, __reader, __connection);"
                : "return new global::Smart.Data.Accessor.Helpers.WrappedReader(__cmd, __reader);").NewLine();
        }
        else if (ownsConnection)
        {
            builder.Indent().Append("return new global::Smart.Data.Accessor.Helpers.WrappedReader(__cmd, __cmd.ExecuteReader(").Append(behaviorArg).Append("), __connection);").NewLine();
        }
        else
        {
            builder.Indent().Append("return new global::Smart.Data.Accessor.Helpers.WrappedReader(__cmd, __cmd.ExecuteReader(").Append(behaviorArg).Append("));").NewLine();
        }
    }

    // CommandBehavior の基底値を名前付きフラグの OR 式へ分解する(既知外のビットは数値キャストで残す)。
    // Decompose a CommandBehavior underlying value into an OR of named flags (unknown bits fall back to a numeric cast).
    private static readonly (int Flag, string Name)[] CommandBehaviorFlags =
    [
        (1, "SingleResult"),
        (2, "SchemaOnly"),
        (4, "KeyInfo"),
        (8, "SingleRow"),
        (16, "SequentialAccess"),
        (32, "CloseConnection")
    ];

    private static string CommandBehaviorText(int behavior)
    {
        if (behavior == 0)
        {
            return "global::System.Data.CommandBehavior.Default";
        }
        var sb = new StringBuilder();
        var remaining = behavior;
        foreach (var (flag, name) in CommandBehaviorFlags)
        {
            if ((remaining & flag) != 0)
            {
                if (sb.Length > 0)
                {
                    sb.Append(" | ");
                }
                sb.Append("global::System.Data.CommandBehavior.").Append(name);
                remaining &= ~flag;
            }
        }
        if (remaining != 0)
        {
            if (sb.Length > 0)
            {
                sb.Append(" | ");
            }
            sb.Append("(global::System.Data.CommandBehavior)").Append(remaining.ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    private static string QueryReaderBehavior(bool singleRow) =>
        singleRow
            ? "global::System.Data.CommandBehavior.SingleResult | global::System.Data.CommandBehavior.SingleRow"
            : "global::System.Data.CommandBehavior.SingleResult";

    private static void EmitInvocation(SourceBuilder builder, MethodModel method, string cancellationExpression, MappingSet? mapping)
    {
        var hasOutputs = method.OutputBindings.Count > 0;

        if ((method.MethodType == MethodType.ExecuteReader) || IsReaderShape(method.ReturnShape))
        {
            EmitReaderInvocation(builder, method, cancellationExpression);
            return;
        }

        if ((method.MethodType == MethodType.Execute) || (method.MethodType == MethodType.ExecuteScalar))
        {
            switch (method.ReturnShape)
            {
                case ReturnShape.Void:
                    builder.Indent().Append("__cmd.ExecuteNonQuery();").NewLine();
                    EmitOutputWriteback(builder, method);
                    break;
                case ReturnShape.Scalar:
                    if (method.MapsProcedureReturnValue)
                    {
                        // ストアドの RETURN 値 → メソッド戻り値。
                        // Stored-procedure RETURN value -> method return value.
                        builder.Indent().Append("__cmd.ExecuteNonQuery();").NewLine();
                        EmitOutputWriteback(builder, method);
                        builder.Indent().Append("return global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<").Append(method.ScalarTypeFullName!).Append(">(__returnValue)!;").NewLine();
                        break;
                    }
                    // [Execute] のスカラー戻り値は影響行数(SDA0302 が int 系へ制限)。[ExecuteScalar] は int を含む任意のスカラーを
                    // ExecuteScalar + ConvertScalar で読む。
                    // An [Execute] scalar return is the affected-row count (SDA0302 restricts it to int shapes).
                    // [ExecuteScalar] reads any scalar (including int) via ExecuteScalar + ConvertScalar.
                    if (method.MethodType == MethodType.Execute)
                    {
                        if (hasOutputs)
                        {
                            builder.Indent().Append("var __result = __cmd.ExecuteNonQuery();").NewLine();
                            EmitOutputWriteback(builder, method);
                            builder.Indent().Append("return __result;").NewLine();
                        }
                        else
                        {
                            builder.Indent().Append("return __cmd.ExecuteNonQuery();").NewLine();
                        }
                    }
                    else
                    {
                        if (hasOutputs)
                        {
                            builder.Indent().Append("var __result = ").Append(BuildScalarReadExpression(method, "__cmd.ExecuteScalar()")).Append(";").NewLine();
                            EmitOutputWriteback(builder, method);
                            builder.Indent().Append("return __result!;").NewLine();
                        }
                        else
                        {
                            builder.Indent().Append("return ").Append(BuildScalarReadExpression(method, "__cmd.ExecuteScalar()")).Append("!;").NewLine();
                        }
                    }
                    break;
                case ReturnShape.Task:
                    builder.Indent().Append("await __cmd.ExecuteNonQueryAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                    EmitOutputWriteback(builder, method);
                    break;
                case ReturnShape.TaskScalar:
                case ReturnShape.ValueTaskScalar:
                    if (method.MapsProcedureReturnValue)
                    {
                        // ストアドの RETURN 値 → メソッド戻り値。
                        // Stored-procedure RETURN value -> method return value.
                        builder.Indent().Append("await __cmd.ExecuteNonQueryAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                        EmitOutputWriteback(builder, method);
                        builder.Indent().Append("return global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<").Append(method.ScalarTypeFullName!).Append(">(__returnValue)!;").NewLine();
                        break;
                    }
                    if (method.MethodType == MethodType.Execute)
                    {
                        if (hasOutputs)
                        {
                            builder.Indent().Append("var __result = await __cmd.ExecuteNonQueryAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                            EmitOutputWriteback(builder, method);
                            builder.Indent().Append("return __result;").NewLine();
                        }
                        else
                        {
                            builder.Indent().Append("return await __cmd.ExecuteNonQueryAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                        }
                    }
                    else
                    {
                        var scalarExecuteAsync = "await __cmd.ExecuteScalarAsync(" + cancellationExpression + ").ConfigureAwait(false)";
                        if (hasOutputs)
                        {
                            builder.Indent().Append("var __result = ").Append(BuildScalarReadExpression(method, scalarExecuteAsync)).Append(";").NewLine();
                            EmitOutputWriteback(builder, method);
                            builder.Indent().Append("return __result!;").NewLine();
                        }
                        else
                        {
                            builder.Indent().Append("return ").Append(BuildScalarReadExpression(method, scalarExecuteAsync)).Append("!;").NewLine();
                        }
                    }
                    break;
                case ReturnShape.ValueTask:
                    builder.Indent().Append("await __cmd.ExecuteNonQueryAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                    EmitOutputWriteback(builder, method);
                    break;
                default:
                    builder.Indent().Append("// unsupported Execute shape").NewLine();
                    break;
            }
            return;
        }

        // Query は共有マッパーと列序数を使って行を読み、戻り値の形に応じて収集または逐次返却する。
        // 列の読み取り順は序数順とは限らないため、SequentialAccess は指定しない。
        // Query reads rows with a shared mapper and column ordinals, buffering or streaming by return shape.
        // SequentialAccess is not used because columns may be read out of ordinal order.
        var ordinalFactory = mapping!.OrdinalsName + "." + mapping.FromName + "(__reader)";
        var entityBody = mapping.MapperName + "(__reader, in __o)";
        switch (method.ReturnShape)
        {
            case ReturnShape.List:
                builder.Indent().Append("using var __reader = __cmd.ExecuteReader(").Append(QueryReaderBehavior(singleRow: false)).Append(");").NewLine();
                builder.Indent().Append("var __list = new global::System.Collections.Generic.List<").Append(method.ElementTypeFullName!).Append(">();").NewLine();
                builder.Indent().Append("if (__reader.Read())").NewLine();
                builder.BeginScope();
                builder.Indent().Append("var __o = ").Append(ordinalFactory).Append(";").NewLine();
                builder.Indent().Append("do").NewLine();
                builder.BeginScope();
                builder.Indent().Append("__list.Add(").Append(entityBody).Append(");").NewLine();
                builder.EndScope();
                builder.Indent().Append("while (__reader.Read());").NewLine();
                builder.EndScope();
                builder.Indent().Append("return __list;").NewLine();
                break;
            case ReturnShape.TaskList:
                builder.Indent().Append("var __reader = await __cmd.ExecuteReaderAsync(").Append(QueryReaderBehavior(singleRow: false)).Append(", ").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                EmitAwaitUsing(builder, "__reader");
                builder.Indent().Append("var __list = new global::System.Collections.Generic.List<").Append(method.ElementTypeFullName!).Append(">();").NewLine();
                builder.Indent().Append("if (await __reader.ReadAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false))").NewLine();
                builder.BeginScope();
                builder.Indent().Append("var __o = ").Append(ordinalFactory).Append(";").NewLine();
                builder.Indent().Append("do").NewLine();
                builder.BeginScope();
                builder.Indent().Append("__list.Add(").Append(entityBody).Append(");").NewLine();
                builder.EndScope();
                builder.Indent().Append("while (await __reader.ReadAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false));").NewLine();
                builder.EndScope();
                builder.Indent().Append("return __list;").NewLine();
                break;
            case ReturnShape.IteratorEnumerable:
                builder.Indent().Append("using var __reader = __cmd.ExecuteReader(").Append(QueryReaderBehavior(singleRow: false)).Append(");").NewLine();
                builder.Indent().Append("if (__reader.Read())").NewLine();
                builder.BeginScope();
                builder.Indent().Append("var __o = ").Append(ordinalFactory).Append(";").NewLine();
                builder.Indent().Append("do").NewLine();
                builder.BeginScope();
                builder.Indent().Append("yield return ").Append(entityBody).Append(";").NewLine();
                builder.EndScope();
                builder.Indent().Append("while (__reader.Read());").NewLine();
                builder.EndScope();
                break;
            case ReturnShape.AsyncEnumerable:
                builder.Indent().Append("var __reader = await __cmd.ExecuteReaderAsync(").Append(QueryReaderBehavior(singleRow: false)).Append(", ").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                EmitAwaitUsing(builder, "__reader");
                builder.Indent().Append("if (await __reader.ReadAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false))").NewLine();
                builder.BeginScope();
                builder.Indent().Append("var __o = ").Append(ordinalFactory).Append(";").NewLine();
                builder.Indent().Append("do").NewLine();
                builder.BeginScope();
                builder.Indent().Append("yield return ").Append(entityBody).Append(";").NewLine();
                builder.EndScope();
                builder.Indent().Append("while (await __reader.ReadAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false));").NewLine();
                builder.EndScope();
                break;
            case ReturnShape.Scalar:
                builder.Indent().Append("using var __reader = __cmd.ExecuteReader(").Append(QueryReaderBehavior(singleRow: true)).Append(");").NewLine();
                builder.Indent().Append("if (__reader.Read())").NewLine();
                builder.BeginScope();
                builder.Indent().Append("var __o = ").Append(ordinalFactory).Append(";").NewLine();
                builder.Indent().Append("return ").Append(entityBody).Append(";").NewLine();
                builder.EndScope();
                builder.Indent().Append("return default!;").NewLine();
                break;
            case ReturnShape.TaskScalar:
            case ReturnShape.ValueTaskScalar:
                builder.Indent().Append("var __reader = await __cmd.ExecuteReaderAsync(").Append(QueryReaderBehavior(singleRow: true)).Append(", ").Append(cancellationExpression).Append(").ConfigureAwait(false);").NewLine();
                EmitAwaitUsing(builder, "__reader");
                builder.Indent().Append("if (await __reader.ReadAsync(").Append(cancellationExpression).Append(").ConfigureAwait(false))").NewLine();
                builder.BeginScope();
                builder.Indent().Append("var __o = ").Append(ordinalFactory).Append(";").NewLine();
                builder.Indent().Append("return ").Append(entityBody).Append(";").NewLine();
                builder.EndScope();
                builder.Indent().Append("return default!;").NewLine();
                break;
            default:
                builder.Indent().Append("// unsupported Query shape").NewLine();
                break;
        }
    }

    private static string BuildColumnReadExpression(ColumnInfo column, string readerVariable, string ordinal)
    {
        var sb = new StringBuilder();
        if (column.Converter is { } converter)
        {
            if (!column.SkipNullCheck)
            {
                sb.Append(readerVariable).Append(".IsDBNull(").Append(ordinal).Append('.').Append(column.PropertyName).Append(')')
                  .Append(" ? default(").Append(column.TypeFullName).Append(")! : ");
            }
            sb.Append(converter.ConverterTypeFullName).Append(".FromDb(");
            if (converter.DbTypedReaderMethod is not null)
            {
                sb.Append(readerVariable).Append('.').Append(converter.DbTypedReaderMethod).Append('(').Append(ordinal).Append('.').Append(column.PropertyName).Append(')');
            }
            else
            {
                sb.Append("global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetValue<")
                  .Append(converter.DbTypeFullName)
                  .Append(">(").Append(readerVariable).Append(", ").Append(ordinal).Append('.').Append(column.PropertyName).Append(')');
            }
            sb.Append(')');
        }
        else if (column.TypedReaderMethod is not null)
        {
            if (!column.SkipNullCheck)
            {
                // DB NULL を対象型の default にする。型を明示しないと nullable 値型が null ではなく 0 になり得る。
                // Map DB NULL to a typed default; an untyped default can turn a nullable value into zero.
                sb.Append(readerVariable).Append(".IsDBNull(").Append(ordinal).Append('.').Append(column.PropertyName).Append(')')
                  .Append(" ? default(").Append(column.TypeFullName).Append(")! : ");
            }
            if (column.EnumCastTypeFullName is not null)
            {
                // 列挙型はリーダーの値を必要に応じて基底型に変換してから復元する。
                // Reconstruct enums from reader values, using an intermediate underlying-type cast when needed.
                sb.Append('(').Append(column.EnumCastTypeFullName).Append(')');
                if (column.EnumUnderlyingCastFullName is not null)
                {
                    sb.Append('(').Append(column.EnumUnderlyingCastFullName).Append(')');
                }
            }
            sb.Append(readerVariable).Append('.').Append(column.TypedReaderMethod).Append('(').Append(ordinal).Append('.').Append(column.PropertyName).Append(')');
        }
        else
        {
            sb.Append("global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetValue<")
              .Append(column.TypeFullName)
              .Append(">(").Append(readerVariable).Append(", ").Append(ordinal).Append('.').Append(column.PropertyName).Append(')');
        }
        return sb.ToString();
    }

    private static void EmitRowMapperMethod(SourceBuilder builder, string ordinalsName, string mapperName, MethodModel template)
    {
        var columns = template.QueryColumns!.Value;
        builder.Indent().Append("[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]").NewLine();
        builder.Indent().Append("private static ").Append(template.ElementTypeFullName!).Append(' ').Append(mapperName)
            .Append("(global::System.Data.Common.DbDataReader reader, in ").Append(ordinalsName).Append(" o)").NewLine();
        builder.BeginScope();
        // Record construction preserves declared defaults for ignored constructor parameters.
        // レコードの構築では、無視されたコンストラクタ引数の宣言時既定値を維持する。
        if (template.UseRecordPrimaryConstructor)
        {
            builder.Indent().Append("return new ").Append(template.ElementTypeFullName!).Append('(');
            var first = true;
            var hasExtraRequired = false;
            foreach (var column in columns)
            {
                // 主 ctor 外（非位置）の required メンバは ctor 引数ではなく後段の初期化子で default! を設定する。
                // A required member outside the primary ctor (non-positional) is set in the trailing initializer, not as a ctor argument.
                if (column.RequiresInitOnlySet)
                {
                    hasExtraRequired = true;
                    continue;
                }
                // 宣言既定値を持つ [Ignore]/プロパティ無し引数は名前付き引数ごと省略し、宣言既定値を生かす。
                // An [Ignore] / property-less parameter with a declared default value omits the named argument so the declared default applies.
                if (column.Ignored && column.HasDefaultValue)
                {
                    continue;
                }
                if (!first)
                {
                    builder.Append(", ");
                }
                first = false;
                builder.Append(column.PropertyName).Append(": ");
                if (column.Ignored)
                {
                    builder.Append("default!");
                }
                else
                {
                    // Assign present columns while preserving initializers for missing settable properties.
                    // 存在する列だけを設定し、欠落列に対応する通常プロパティの初期値を維持する。
                    builder.Append("o.").Append(column.PropertyName).Append(" < 0 ? default(").Append(column.TypeFullName).Append(")! : (")
                        .Append(BuildColumnReadExpression(column, "reader", "o")).Append(')');
                }
            }
            builder.Append(')');
            if (hasExtraRequired)
            {
                builder.Append(" { ");
                var firstExtra = true;
                foreach (var column in columns)
                {
                    if (!column.RequiresInitOnlySet)
                    {
                        continue;
                    }
                    if (!firstExtra)
                    {
                        builder.Append(", ");
                    }
                    firstExtra = false;
                    builder.Append(column.PropertyName).Append(" = default!");
                }
                builder.Append(" }");
            }
            builder.Append(';').NewLine();
        }
        else
        {
            var hasInitOnly = false;
            foreach (var column in columns)
            {
                if (column.RequiresInitOnlySet)
                {
                    hasInitOnly = true;
                    break;
                }
            }
            if (hasInitOnly)
            {
                builder.Indent().Append("var entity = new ").Append(template.ElementTypeFullName!).NewLine();
                builder.Indent().Append("{").NewLine();
                builder.IndentLevel++;
                foreach (var column in columns)
                {
                    if (!column.RequiresInitOnlySet)
                    {
                        continue;
                    }
                    // マップ対象外の required（[Ignore]・非 public）は列読み取り無しで default! を設定する（CS9035 回避）。
                    // An unmapped required member ([Ignore] / non-public) receives default! with no column read (avoiding CS9035).
                    if (column.Ignored)
                    {
                        builder.Indent().Append(column.PropertyName).Append(" = default!,").NewLine();
                        continue;
                    }
                    builder.Indent().Append(column.PropertyName).Append(" = o.").Append(column.PropertyName)
                        .Append(" < 0 ? default(").Append(column.TypeFullName).Append(")! : (").Append(BuildColumnReadExpression(column, "reader", "o")).Append("),").NewLine();
                }
                builder.IndentLevel--;
                builder.Indent().Append("};").NewLine();
            }
            else
            {
                builder.Indent().Append("var entity = new ").Append(template.ElementTypeFullName!).Append("();").NewLine();
            }
            foreach (var column in columns)
            {
                if (column.RequiresInitOnlySet)
                {
                    continue;
                }
                builder.Indent().Append("if (o.").Append(column.PropertyName).Append(" >= 0) entity.").Append(column.PropertyName)
                    .Append(" = ").Append(BuildColumnReadExpression(column, "reader", "o")).Append(';').NewLine();
            }
            builder.Indent().Append("return entity;").NewLine();
        }
        builder.EndScope();
    }

    // 列数に応じて直接比較とハッシュ照合を切り替える。閾値は列順を前提としないマイクロベンチに基づく。
    // Switch between direct and hash matching by column count; the threshold comes from order-independent microbenchmarks.
    private const int NarrowOrdinalGroupThreshold = 16;

    // 非空の列名で常に範囲内となるハッシュのサンプリング位置。
    // 衝突経路のテストはこの候補集合に依存するため、変更時は併せて見直す。
    // Sampling positions must be in range for every nonempty name.
    // Collision-path tests depend on this set and must be revisited if it changes.
    private static readonly (string Expression, Func<int, int> Index)[] SamplingPositions =
    [
        ("0", static _ => 0),
        ("__length - 1", static length => length - 1),
        ("__length >> 1", static length => length >> 1),
        ("__length >> 2", static length => length >> 2),
        ("(__length * 3) >> 2", static length => (length * 3) >> 2),
        ("(__length - 1) >> 1", static length => (length - 1) >> 1),
        ("((__length - 1) * 3) >> 2", static length => ((length - 1) * 3) >> 2),
        ("((__length - 1) * 7) >> 3", static length => ((length - 1) * 7) >> 3),
        ("((__length - 1) * 5) >> 3", static length => ((length - 1) * 5) >> 3),
        ("(__length - 1) >> 3", static length => (length - 1) >> 3)
    ];

    // 既定の先頭・中央・末尾の組は、衝突しなければ優先する。
    // Prefer the default first/middle/last positions when they do not collide.
    private static readonly (int A, int B, int C) DefaultSamplingTriple = (0, 2, 1);

    private static int ComputeSamplingHash(string value, (int A, int B, int C) triple)
    {
        // Generation-time constants must match the hashes computed by generated code at runtime.
        // 生成時の定数と生成コードの実行時ハッシュは一致していなければならない。
        var length = value.Length;
        return (length << 16) ^
               (Char.ToUpperInvariant(value[SamplingPositions[triple.A].Index(length)]) << 8) ^
               (Char.ToUpperInvariant(value[SamplingPositions[triple.B].Index(length)]) << 4) ^
               Char.ToUpperInvariant(value[SamplingPositions[triple.C].Index(length)]);
    }

    private static bool IsSamplingTripleSafe(List<string> groupNames, (int A, int B, int C) triple)
    {
        // 生成時と実行時のランタイム差やサロゲートにより一致を取りこぼさないよう、ASCII の位置だけを使う。
        // Sample only ASCII positions so runtime differences and surrogates cannot cause missed matches.
        foreach (var name in groupNames)
        {
            var length = name.Length;
            if ((name[SamplingPositions[triple.A].Index(length)] > 0x7F) ||
                (name[SamplingPositions[triple.B].Index(length)] > 0x7F) ||
                (name[SamplingPositions[triple.C].Index(length)] > 0x7F))
            {
                return false;
            }
        }
        return true;
    }

    private static int CountSamplingCollisions(List<string> groupNames, (int A, int B, int C) triple)
    {
        var seen = new HashSet<int>();
        var collisions = 0;
        foreach (var name in groupNames)
        {
            if (!seen.Add(ComputeSamplingHash(name, triple)))
            {
                collisions++;
            }
        }
        return collisions;
    }

    private static (int A, int B, int C)? SelectSamplingTriple(List<string> groupNames)
    {
        // 安全なサンプリング位置から衝突の少ない組を選び、選べなければ直接比較に戻す。
        // Choose safe sampling positions with few collisions, or fall back to direct comparison.
        foreach (var name in groupNames)
        {
            if (name.Length == 0)
            {
                return null;
            }
        }

        if (IsSamplingTripleSafe(groupNames, DefaultSamplingTriple) &&
            (CountSamplingCollisions(groupNames, DefaultSamplingTriple) == 0))
        {
            return DefaultSamplingTriple;
        }

        (int A, int B, int C)? best = null;
        var bestCollisions = int.MaxValue;
        for (var a = 0; a < SamplingPositions.Length; a++)
        {
            for (var b = 0; b < SamplingPositions.Length; b++)
            {
                for (var c = 0; c < SamplingPositions.Length; c++)
                {
                    var candidate = (a, b, c);
                    if (!IsSamplingTripleSafe(groupNames, candidate))
                    {
                        continue;
                    }
                    var collisions = CountSamplingCollisions(groupNames, candidate);
                    if (collisions < bestCollisions)
                    {
                        bestCollisions = collisions;
                        best = candidate;
                        if (collisions == 0)
                        {
                            return best;
                        }
                    }
                }
            }
        }
        return best;
    }

    private static void EmitOrdinalCacheStruct(SourceBuilder builder, string ordinalsName, string fromName, MethodModel template, bool skipLocalsInit)
    {
        // 列名を大文字小文字を区別せずにまとめ、欠落列を許容する序数キャッシュを生成する。
        // Group column names case-insensitively and generate an ordinal cache that tolerates missing columns.
        var columns = template.QueryColumns!.Value;
        var mapped = new List<ColumnInfo>();
        foreach (var column in columns)
        {
            if (!column.Ignored)
            {
                mapped.Add(column);
            }
        }
        var groupNames = new List<string>();
        var groupIndexByColumn = new int[mapped.Count];
        var groupIdByName = new Dictionary<string, int>(mapped.Count, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < mapped.Count; i++)
        {
            var columnName = mapped[i].ColumnName;
            if (!groupIdByName.TryGetValue(columnName, out var groupIndex))
            {
                groupIndex = groupNames.Count;
                groupIdByName.Add(columnName, groupIndex);
                groupNames.Add(columnName);
            }
            groupIndexByColumn[i] = groupIndex;
        }
        var groupCountText = groupNames.Count.ToString(CultureInfo.InvariantCulture);
        // ハッシュ照合の等価性を保証できない場合も直接比較を使う。
        // Use direct comparison whenever hash matching cannot guarantee equivalent results.
        var samplingTriple = groupNames.Count > NarrowOrdinalGroupThreshold ? SelectSamplingTriple(groupNames) : null;
        var useDirectComparison = samplingTriple is null;
        var matchMethodName = useDirectComparison ? string.Empty : UniqueStructMemberName("__Match", columns);

        builder.Indent().Append("private readonly struct ").Append(ordinalsName).NewLine();
        builder.BeginScope();
        foreach (var column in mapped)
        {
            builder.Indent().Append("public readonly int ").Append(column.PropertyName).Append(";").NewLine();
        }
        builder.NewLine();
        // 列名と引数名の衝突やフィールドの隠蔽を避けてキャッシュを初期化する。
        // Initialize the cache without parameter-name collisions or field shadowing.
        var ctorParams = String.Join(", ", Enumerable.Range(0, mapped.Count).Select(static x => "int p" + x.ToString(CultureInfo.InvariantCulture)));
        builder.Indent().Append("private ").Append(ordinalsName).Append("(").Append(ctorParams).Append(")").NewLine();
        builder.BeginScope();
        for (var i = 0; i < mapped.Count; i++)
        {
            builder.Indent().Append("this.").Append(mapped[i].PropertyName).Append(" = p").Append(i.ToString(CultureInfo.InvariantCulture)).Append(";").NewLine();
        }
        builder.EndScope();
        builder.NewLine();
        // Only the name-matching body stackallocs; the direct-comparison body has no scratch buffer, so it
        // gains nothing from skipping the zeroing.
        // stackalloc するのは名前照合の経路だけで、直接比較の経路には作業バッファが無いため付けても意味がない。
        if (skipLocalsInit && !useDirectComparison)
        {
            builder.Indent().Append("[global::System.Runtime.CompilerServices.SkipLocalsInit]").NewLine();
        }

        builder.Indent().Append("public static ").Append(ordinalsName).Append(' ').Append(fromName).Append("(global::System.Data.Common.DbDataReader reader)").NewLine();
        builder.BeginScope();
        if (useDirectComparison)
        {
            EmitDirectComparisonFromBody(builder, groupNames, groupIndexByColumn, mapped.Count);
        }
        else
        {
            builder.Indent().Append("global::System.Span<int> __ordinals = stackalloc int[").Append(groupCountText).Append("];").NewLine();
            builder.Indent().Append("__ordinals.Fill(-1);").NewLine();
            builder.Indent().Append("var __resolved = 0;").NewLine();
            builder.Indent().Append("var __fieldCount = reader.FieldCount;").NewLine();
            builder.Indent().Append("for (var __i = 0; __i < __fieldCount; __i++)").NewLine();
            builder.BeginScope();
            builder.Indent().Append("var __index = ").Append(matchMethodName).Append("(reader.GetName(__i));").NewLine();
            builder.Indent().Append("if ((__index >= 0) && (__ordinals[__index] < 0))").NewLine();
            builder.BeginScope();
            builder.Indent().Append("__ordinals[__index] = __i;").NewLine();
            builder.Indent().Append("__resolved++;").NewLine();
            builder.Indent().Append("if (__resolved == ").Append(groupCountText).Append(") break;").NewLine();
            builder.EndScope();
            builder.EndScope();
            builder.Indent().Append("return new(");
            for (var i = 0; i < mapped.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }
                builder.Append("__ordinals[").Append(groupIndexByColumn[i].ToString(CultureInfo.InvariantCulture)).Append("]");
            }
            builder.Append(");").NewLine();
        }
        builder.EndScope();
        if (samplingTriple is { } triple)
        {
            builder.NewLine();
            EmitHashMatchMethod(builder, matchMethodName, groupNames, triple);
        }
        builder.EndScope();
    }

    private static void EmitHashMatchMethod(SourceBuilder builder, string matchMethodName, List<string> groupNames, (int A, int B, int C) triple)
    {
        // 空の列名は一致なしとし、ハッシュで候補を絞って文字列比較で一致を確定する。
        // Treat empty names as unmatched; narrow candidates by hash and confirm with string comparison.
        builder.Indent().Append("private static int ").Append(matchMethodName).Append("(string name)").NewLine();
        builder.BeginScope();
        builder.Indent().Append("var __length = name.Length;").NewLine();
        builder.Indent().Append("if (__length == 0) return -1;").NewLine();
        builder.Indent().Append("switch ((__length << 16) ^ (global::System.Char.ToUpperInvariant(name[")
            .Append(SamplingPositions[triple.A].Expression).Append("]) << 8) ^ (global::System.Char.ToUpperInvariant(name[")
            .Append(SamplingPositions[triple.B].Expression).Append("]) << 4) ^ global::System.Char.ToUpperInvariant(name[")
            .Append(SamplingPositions[triple.C].Expression).Append("]))").NewLine();
        builder.BeginScope();

        // 衝突する名前を同じ case にまとめ、重複ラベルを避けつつ安定した順序で出力する。
        // Group colliding names into one case to avoid duplicate labels and stabilize output order.
        var buckets = new Dictionary<int, List<int>>(groupNames.Count);
        var hashOrder = new List<int>(groupNames.Count);
        for (var groupIndex = 0; groupIndex < groupNames.Count; groupIndex++)
        {
            var hash = ComputeSamplingHash(groupNames[groupIndex], triple);
            if (!buckets.TryGetValue(hash, out var members))
            {
                members = [];
                buckets.Add(hash, members);
                hashOrder.Add(hash);
            }
            members.Add(groupIndex);
        }
        hashOrder.Sort();

        foreach (var hash in hashOrder)
        {
            var members = buckets[hash];
            builder.Indent().Append("case ").Append(hash.ToString(CultureInfo.InvariantCulture)).Append(":").NewLine();
            builder.IndentLevel++;
            if (members.Count == 1)
            {
                builder.Indent().Append("return global::System.String.Equals(name, ")
                    .Append(CodeExpressionHelper.StringLiteral(groupNames[members[0]]))
                    .Append(", global::System.StringComparison.OrdinalIgnoreCase) ? ")
                    .Append(members[0].ToString(CultureInfo.InvariantCulture)).Append(" : -1;").NewLine();
            }
            else
            {
                foreach (var groupIndex in members)
                {
                    builder.Indent().Append("if (global::System.String.Equals(name, ")
                        .Append(CodeExpressionHelper.StringLiteral(groupNames[groupIndex]))
                        .Append(", global::System.StringComparison.OrdinalIgnoreCase)) return ")
                        .Append(groupIndex.ToString(CultureInfo.InvariantCulture)).Append(";").NewLine();
                }
                builder.Indent().Append("return -1;").NewLine();
            }
            builder.IndentLevel--;
        }
        builder.Indent().Append("default: return -1;").NewLine();
        builder.EndScope();
        builder.EndScope();
    }

    private static void EmitDirectComparisonFromBody(SourceBuilder builder, List<string> groupNames, int[] groupIndexByColumn, int mappedCount)
    {
        // 列名を直接比較し、各グループの最初の一致を保持して全列解決後に走査を終える。
        // Compare names directly, keeping the first match per group and stopping once all groups are resolved.
        for (var groupIndex = 0; groupIndex < groupNames.Count; groupIndex++)
        {
            builder.Indent().Append("var __ord").Append(groupIndex.ToString(CultureInfo.InvariantCulture)).Append(" = -1;").NewLine();
        }
        if (groupNames.Count > 1)
        {
            builder.Indent().Append("var __resolved = 0;").NewLine();
        }
        builder.Indent().Append("var __fieldCount = reader.FieldCount;").NewLine();
        builder.Indent().Append("for (var __i = 0; __i < __fieldCount; __i++)").NewLine();
        builder.BeginScope();
        if (groupNames.Count == 1)
        {
            builder.Indent().Append("if (global::System.String.Equals(reader.GetName(__i), ")
                .Append(CodeExpressionHelper.StringLiteral(groupNames[0]))
                .Append(", global::System.StringComparison.OrdinalIgnoreCase))").NewLine();
            builder.BeginScope();
            builder.Indent().Append("__ord0 = __i;").NewLine();
            builder.Indent().Append("break;").NewLine();
            builder.EndScope();
        }
        else
        {
            builder.Indent().Append("var __name = reader.GetName(__i);").NewLine();
            for (var groupIndex = 0; groupIndex < groupNames.Count; groupIndex++)
            {
                var ordinalLocal = "__ord" + groupIndex.ToString(CultureInfo.InvariantCulture);
                builder.Indent().Append(groupIndex == 0 ? "if ((" : "else if ((").Append(ordinalLocal)
                    .Append(" < 0) && global::System.String.Equals(__name, ")
                    .Append(CodeExpressionHelper.StringLiteral(groupNames[groupIndex]))
                    .Append(", global::System.StringComparison.OrdinalIgnoreCase))").NewLine();
                builder.BeginScope();
                builder.Indent().Append(ordinalLocal).Append(" = __i;").NewLine();
                builder.Indent().Append("__resolved++;").NewLine();
                builder.EndScope();
            }
            builder.Indent().Append("if (__resolved == ").Append(groupNames.Count.ToString(CultureInfo.InvariantCulture)).Append(") break;").NewLine();
        }
        builder.EndScope();
        builder.Indent().Append("return new(");
        for (var i = 0; i < mappedCount; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }
            builder.Append("__ord").Append(groupIndexByColumn[i].ToString(CultureInfo.InvariantCulture));
        }
        builder.Append(");").NewLine();
    }
}
