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
        public ValueBindingInfo Binding { get; init; } = ValueBindingInfo.None;
        public ValueBindingInfo? ElementBinding { get; init; }
        public Direction Direction { get; init; } = Direction.Input;
        public string? OutputHandleName { get; init; }
    }

    public enum Direction
    {
        Input,
        Output,
        InputOutput,
        ReturnValue
    }

    public static EmitResult Emit(IReadOnlyList<NodeBase> nodes, ISet<string> knownParameters)
        => Emit(nodes, knownParameters, _ => null, _ => null, '@');

    public static EmitResult Emit(
        IReadOnlyList<NodeBase> nodes,
        ISet<string> knownParameters,
        Func<string, ParameterAttributes?> attributeLookup)
        => Emit(nodes, knownParameters, attributeLookup, _ => null, '@');

    public static EmitResult Emit(
        IReadOnlyList<NodeBase> nodes,
        ISet<string> knownParameters,
        Func<string, ParameterAttributes?> attributeLookup,
        Func<string, ParameterAttributes?> memberLookup,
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
                    var nameLiteral = CodeExpressionHelper.StringLiteral(parameterName);
                    var attributes = attributeLookup(root);
                    var direction = attributes?.Direction ?? Direction.Input;
                    var binding = attributes?.Binding ?? ValueBindingInfo.None;
                    var elementBinding = attributes?.ElementBinding;
                    if (parameterNode.Name.Contains('.'))
                    {
                        var memberAttributes = direction == Direction.Input ? memberLookup(parameterNode.Name) : null;
                        binding = memberAttributes?.Binding ?? ValueBindingInfo.None;
                        elementBinding = memberAttributes?.ElementBinding;
                    }
                    if (parameterNode.IsMultiple)
                    {
                        hasDynamicSql = true;
                        requiresIEnumerable = true;
                        sb.Append(InParameters(nameLiteral, parameterNode.Name, elementBinding ?? binding with { EnumUnderlyingFullName = null, Provider = null, Converter = null })).Append(";\n");
                    }
                    else if (direction == Direction.Input)
                    {
                        sb.Append("__sb.Append(").Append(nameLiteral).Append(");\n");
                        staticSql.Append(parameterName);
                        EmitParamLine(CodeExpressionHelper.InParameter("__cmd", nameLiteral, parameterNode.Name, binding) + ";");
                    }
                    else
                    {
                        var dbTypeExpression = binding.DbTypeExpression ?? "global::System.Data.DbType.Object";
                        var sizeArg = binding.Size is { } size ? ", " + size.ToString(CultureInfo.InvariantCulture) : string.Empty;
                        var handle = attributes?.OutputHandleName ?? $"__op_{parameterNode.Name}";
                        outputBindings.Add(new OutputBinding(parameterNode.Name, handle));
                        sb.Append("__sb.Append(").Append(nameLiteral).Append(");\n");
                        staticSql.Append(parameterName);
                        switch (direction)
                        {
                            case Direction.Output:
                                EmitParamLine(
                                    $"{handle} = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddOutParameter(__cmd, {nameLiteral}, {dbTypeExpression}{sizeArg});");
                                break;
                            case Direction.InputOutput:
                                EmitParamLine(
                                    $"{handle} = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddInOutParameter(__cmd, {nameLiteral}, {CodeExpressionHelper.ConvertedValue(parameterNode.Name, binding)}, {dbTypeExpression}{sizeArg});");
                                break;
                            case Direction.ReturnValue:
                                EmitParamLine(
                                    $"{handle} = global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddReturnValueParameter(__cmd, {nameLiteral}, {dbTypeExpression});");
                                break;
                        }
                        if ((binding.Provider is { } provider) && (direction is Direction.Output or Direction.InputOutput))
                        {
                            EmitParamLine($"(({provider.ParameterTypeFullName}){handle}).{provider.PropertyName} = {provider.ValueExpression};");
                        }
                    }
                    break;
                }

                case RawSqlNode rawSqlNode:
                    hasDynamicSql = true;
                    sb.Append(CodeExpressionHelper.ExecuteHelper).Append(".AppendRaw(__sb, ")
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

    private static string InParameters(string nameLiteral, string valueExpression, ValueBindingInfo element)
    {
        var bind = (element.EnumUnderlyingFullName is not null) || (element.Provider is not null) || (element.Converter is not null)
            ? $", static (__c, __n, __v) => {CodeExpressionHelper.InParameter("__c", "__n", "__v", element)}"
            : CodeExpressionHelper.DbTypeSizeArgs(element.DbTypeExpression, element.Size);
        return $"{CodeExpressionHelper.ExecuteHelper}.AddInParameters(__sb, __cmd, {nameLiteral}, {valueExpression}{bind})";
    }
}
