namespace Smart.Data.Accessor.Generator.Sql;

using System.Globalization;
using System.Text;

using Smart.Data.Accessor.Generator.Helpers;
using Smart.Data.Accessor.Generator.Sql.Nodes;
using Smart.Data.Accessor.Shared.Helpers;

// 解析済みの SQL ノードから SQL 構築とパラメータ束縛のコードを生成し、
// 静的 SQL の最適化や呼び出し側の検証に必要な情報をまとめる。
// Emits SQL construction and parameter binding code from parsed nodes, together with
// information needed for static SQL optimization and caller-side validation.
internal static class NodeEmitter
{
    // SQL の構築結果と、アクセサの実装・検証に必要な付随情報を保持する。
    // Holds generated SQL code and metadata needed to implement and validate the accessor.
    public sealed class EmitResult
    {
        public string Code { get; }

        // 動的な構築が不要な場合だけ、実行時の文字列組み立てを省ける。
        // When SQL is static, runtime string construction can be skipped.
        public string? StaticSqlText { get; }

        public string StaticParameterCode { get; }

        public IReadOnlyList<string> UndefinedParameters { get; }

        public bool RequiresIEnumerable { get; }

        public IReadOnlyList<OutputBinding> OutputBindings { get; }

        public EmitResult(
            string code,
            string? staticSqlText,
            string staticParameterCode,
            IReadOnlyList<string> undefined,
            bool requiresIEnumerable,
            IReadOnlyList<OutputBinding> outputBindings)
        {
            Code = code;
            StaticSqlText = staticSqlText;
            StaticParameterCode = staticParameterCode;
            UndefinedParameters = undefined;
            RequiresIEnumerable = requiresIEnumerable;
            OutputBindings = outputBindings;
        }
    }

    // 実行後に出力値を引数へ書き戻すための対応を保持する。
    // Holds the binding used to write an output value back to an argument after execution.
    public sealed record OutputBinding(string ParameterName, string HandleName);

    // メソッド引数の属性から得た、パラメータ束縛に必要な設定を保持する。
    // Holds parameter binding settings derived from method argument attributes.
    public sealed class ParameterAttributes
    {
        public string? DbTypeExpression { get; init; }
        public int? Size { get; init; }
        public Direction Direction { get; init; } = Direction.Input;
        public string? OutputHandleName { get; init; }

        // 単独の引数を束縛するときに列挙型を基底型へ変換し、実行時の型変換を避ける。
        // Convert a bare enum argument to its underlying type to avoid runtime conversion.
        public string? EnumUnderlyingFullName { get; init; }

        public bool IsNullableEnum { get; init; }

        // プロバイダー固有のパラメータ型設定。
        // Provider-specific parameter type settings.
        public string? ProviderParameterTypeFullName { get; init; }
        public string? ProviderPropertyName { get; init; }
        public string? ProviderValueExpression { get; init; }

        // 型ハンドラーを使用する入力値の変換設定。
        // Input conversion settings for a type handler.
        public string? ConverterTypeFullName { get; init; }
        public bool ConverterValueIsNullable { get; init; }

        public string? ConverterDbTypeFullName { get; init; }
        public string? ConverterClrTypeFullName { get; init; }
    }

    public enum Direction
    {
        Input,
        Output,
        InputOutput,
        ReturnValue
    }

    public static EmitResult Emit(IReadOnlyList<NodeBase> nodes, ISet<string> knownParameters)
        => Emit(nodes, knownParameters, _ => null, '@');

    public static EmitResult Emit(
        IReadOnlyList<NodeBase> nodes,
        ISet<string> knownParameters,
        Func<string, ParameterAttributes?> attributeLookup)
        => Emit(nodes, knownParameters, attributeLookup, '@');

    public static EmitResult Emit(
        IReadOnlyList<NodeBase> nodes,
        ISet<string> knownParameters,
        Func<string, ParameterAttributes?> attributeLookup,
        char bindMarker)
    {
        var sb = new StringBuilder();
        var sbStaticParam = new StringBuilder();
        var staticSql = new StringBuilder();
        var hasDynamicSql = false;
        var undefined = new List<string>();
        var requiresIEnumerable = false;
        var outputBindings = new List<OutputBinding>();
        var counter = 0;

        // 静的 SQL と動的 SQL の両方で共通のパラメータ束縛を使う。
        // Share parameter bindings between the static and dynamic SQL paths.
        void EmitParamLine(string line)
        {
            sb.Append(line).Append('\n');
            sbStaticParam.Append(line).Append('\n');
        }

        // ノードごとに SQL と束縛コードを組み立て、静的 SQL として扱えるか判定する。
        // Assemble SQL and bindings from the nodes and determine whether the SQL is static.
        // using ディレクティブはアクセサ単位で出力されるため、メソッド本体には含めない。
        // Using directives are emitted at accessor level, not in method bodies.
        foreach (var node in nodes)
        {
            switch (node)
            {
                case SqlNode sqlNode:
                    if (!String.IsNullOrEmpty(sqlNode.Sql))
                    {
                        sb.Append("__sb.Append(").Append(CodeExpressionHelper.StringLiteral(sqlNode.Sql)).Append(");\n");
                        staticSql.Append(sqlNode.Sql);
                    }
                    break;

                case ParameterNode parameterNode:
                {
                    var root = StringHelper.ExtractRoot(parameterNode.Name);
                    if (!knownParameters.Contains(root))
                    {
                        undefined.Add(parameterNode.Name);
                    }
                    var parameterName = bindMarker + "p" + counter++;
                    var attributes = attributeLookup(root);
                    var sizeArg = attributes?.Size is { } size ? ", " + size.ToString(CultureInfo.InvariantCulture) : string.Empty;
                    var direction = attributes?.Direction ?? Direction.Input;
                    // メンバー参照の末端型はここでは不明なため、単独の引数だけに変換設定を適用する。
                    // The leaf type of a member access is unknown here, so apply conversions only to bare arguments.
                    var valueExpression = parameterNode.Name;
                    var inMethod = "AddInParameter";
                    if (!parameterNode.Name.Contains('.'))
                    {
                        if (attributes?.ConverterTypeFullName is { } converter)
                        {
                            inMethod = CodeExpressionHelper.AddInParameterConverter(converter, attributes.ConverterDbTypeFullName!, attributes.ConverterClrTypeFullName!);
                        }
                        else if (attributes?.EnumUnderlyingFullName is { } enumUnderlying)
                        {
                            valueExpression = CodeExpressionHelper.EnumCastValue(enumUnderlying, attributes.IsNullableEnum, parameterNode.Name);
                        }
                    }
                    var hasProvider = (attributes?.ProviderParameterTypeFullName is not null)
                        && (attributes.ProviderPropertyName is not null)
                        && (attributes.ProviderValueExpression is not null);
                    if (parameterNode.IsMultiple)
                    {
                        hasDynamicSql = true;
                        requiresIEnumerable = true;
                        sb.Append("global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddInParameters(__sb, __cmd, ")
                            .Append(CodeExpressionHelper.StringLiteral(parameterName))
                            .Append(", ")
                            .Append(parameterNode.Name)
                            .Append(CodeExpressionHelper.DbTypeSizeArgs(attributes?.DbTypeExpression, null))
                            .Append(");\n");
                    }
                    else if (direction == Direction.Input)
                    {
                        sb.Append("__sb.Append(").Append(CodeExpressionHelper.StringLiteral(parameterName)).Append(");\n");
                        staticSql.Append(parameterName);
                        if (hasProvider)
                        {
                            var providerSizeArg = attributes?.Size is { } providerSize
                                ? ", size: " + providerSize.ToString(CultureInfo.InvariantCulture)
                                : string.Empty;
                            EmitParamLine(
                                $"(({attributes!.ProviderParameterTypeFullName})global::Smart.Data.Accessor.Helpers.ExecuteHelper.{inMethod}(__cmd, {CodeExpressionHelper.StringLiteral(parameterName)}, {valueExpression}{providerSizeArg})).{attributes.ProviderPropertyName} = {attributes.ProviderValueExpression};");
                        }
                        else
                        {
                            EmitParamLine(
                                $"global::Smart.Data.Accessor.Helpers.ExecuteHelper.{inMethod}(__cmd, {CodeExpressionHelper.StringLiteral(parameterName)}, {valueExpression}{CodeExpressionHelper.DbTypeSizeArgs(attributes?.DbTypeExpression, attributes?.Size)});");
                        }
                    }
                    else
                    {
                        var dbTypeExpression = attributes?.DbTypeExpression ?? "global::System.Data.DbType.Object";
                        var handle = attributes?.OutputHandleName ?? $"__op_{parameterNode.Name}";
                        outputBindings.Add(new OutputBinding(parameterNode.Name, handle));
                        sb.Append("__sb.Append(").Append(CodeExpressionHelper.StringLiteral(parameterName)).Append(");\n");
                        staticSql.Append(parameterName);
                        switch (direction)
                        {
                            case Direction.Output:
                                EmitParamLine(
                                    $"{handle} = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddOutParameter(__cmd, {CodeExpressionHelper.StringLiteral(parameterName)}, {dbTypeExpression}{sizeArg});");
                                break;
                            case Direction.InputOutput:
                                EmitParamLine(
                                    $"{handle} = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddInOutParameter(__cmd, {CodeExpressionHelper.StringLiteral(parameterName)}, {valueExpression}, {dbTypeExpression}{sizeArg});");
                                break;
                            case Direction.ReturnValue:
                                EmitParamLine(
                                    $"{handle} = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddReturnValueParameter(__cmd, {CodeExpressionHelper.StringLiteral(parameterName)}, {dbTypeExpression});");
                                break;
                        }
                        if (hasProvider && (direction is Direction.Output or Direction.InputOutput))
                        {
                            EmitParamLine(
                                $"(({attributes!.ProviderParameterTypeFullName}){handle}).{attributes.ProviderPropertyName} = {attributes.ProviderValueExpression};");
                        }
                    }
                    break;
                }

                case RawSqlNode rawSqlNode:
                    hasDynamicSql = true;
                    sb.Append("__sb.Append(")
                        .Append(rawSqlNode.Source)
                        .Append(");\n");
                    break;

                case CodeNode codeNode:
                    hasDynamicSql = true;
                    sb.Append(codeNode.Code).Append('\n');
                    break;
            }
        }

        return new EmitResult(
            sb.ToString(),
            hasDynamicSql ? null : staticSql.ToString(),
            hasDynamicSql ? string.Empty : sbStaticParam.ToString(),
            undefined,
            requiresIEnumerable,
            outputBindings);
    }
}
