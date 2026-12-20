namespace Smart.Data.Accessor.Shared.Builders;

using System.Text;

using Smart.Data.Accessor.Shared.Helpers;

using SourceGenerateHelper;

// 各プロバイダーのクエリビルダー生成で共通するメソッドとパラメータ束縛のコードを出力する。
// Emits method scaffolding and parameter binding code shared by provider query builders.
internal static class SqlEmit
{
    public const string QueryBuilderMethodSuffix = "__QueryBuilder";

    public static void OpenMethod(SourceBuilder builder, string methodName, EquatableArray<ParameterBinding> valueParams)
    {
        var sig = new StringBuilder();
        sig.Append("ref global::Smart.Data.Accessor.BuilderContext __context");
        foreach (var parameter in valueParams)
        {
            sig.Append(", ").Append(parameter.TypeFullName).Append(' ').Append(CSharpIdentifier.Escape(parameter.Name));
        }

        builder.Indent().Append("private static void ").Append(methodName).Append(QueryBuilderMethodSuffix)
            .Append("(").Append(sig.ToString()).Append(")").NewLine();
        builder.BeginScope();
        builder.Indent().Append("var __cmd = __context.Command;").NewLine();
    }

    public static void CloseMethod(SourceBuilder builder) => builder.EndScope();

    public static List<ParameterBinding> BindParams(EquatableArray<ParameterBinding> valueParams)
        => valueParams.Where(static x => !x.Flags.IsLimit() && !x.Flags.IsOffset()).ToList();

    public static void EmitCommandText(SourceBuilder builder, string sql)
        => builder.Indent().Append("__cmd.CommandText = ").Append(CodeExpressionHelper.StringLiteral(sql)).Append(";").NewLine();

    public static void EmitColumnParameter(SourceBuilder builder, string paramName, string valueExpression, ColumnBinding column)
    {
        if (column.Converter is { } converter)
        {
            builder.Indent()
                .Append("global::Smart.Data.Accessor.Helpers.ExecuteHelper.")
                .Append(CodeExpressionHelper.AddInParameterConverter(converter.ConverterTypeFullName, converter.DbTypeFullName, converter.ClrTypeFullName))
                .Append("(__cmd, ")
                .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ")
                .Append(valueExpression)
                .Append(CodeExpressionHelper.DbTypeSizeArgs(column.DbTypeExpression, column.Size))
                .Append(");").NewLine();
            return;
        }

        builder.Indent()
            .Append("global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddInParameter(__cmd, ")
            .Append(CodeExpressionHelper.StringLiteral(paramName)).Append(", ")
            .Append(ColumnValueArg(valueExpression, column))
            .Append(CodeExpressionHelper.DbTypeSizeArgs(column.DbTypeExpression, column.Size))
            .Append(");").NewLine();
    }

    private static string ColumnValueArg(string valueExpression, ColumnBinding column)
        => column.EnumUnderlyingFullName is not null
            ? CodeExpressionHelper.EnumCastValue(column.EnumUnderlyingFullName, column.IsNullableEnum, valueExpression)
            : valueExpression;

    public static void EmitValueParamBinding(SourceBuilder builder, ParameterBinding parameter, char marker)
        => builder.Indent()
            .Append("global::Smart.Data.Accessor.Helpers.ExecuteHelper.AddInParameter(__cmd, ")
            .Append(CodeExpressionHelper.StringLiteral(marker + parameter.Name)).Append(", ")
            .Append(ValueParamArg(parameter))
            .Append(CodeExpressionHelper.DbTypeSizeArgs(parameter.DbTypeExpression, parameter.Size))
            .Append(");").NewLine();

    private static string ValueParamArg(ParameterBinding parameter)
        => parameter.EnumUnderlyingFullName is not null
            ? CodeExpressionHelper.EnumCastValue(parameter.EnumUnderlyingFullName, parameter.IsNullableEnum, CSharpIdentifier.Escape(parameter.Name))
            : CSharpIdentifier.Escape(parameter.Name);

    public static string MemberAccess(string parameterName, string propertyName) =>
        CSharpIdentifier.Escape(parameterName) + "." + CSharpIdentifier.Escape(propertyName);
}
