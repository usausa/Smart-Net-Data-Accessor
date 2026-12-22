namespace Smart.Data.Accessor.Shared.Helpers;

using System.Globalization;
using System.Text;

// アクセサとクエリビルダーの生成に共通する C# の値式やリテラルを組み立てる。
// Builds C# value expressions and literals shared by accessor and query builder generators.
internal static class CodeExpressionHelper
{
    public const string ExecuteHelper = "global::Smart.Data.Accessor.Helpers.ExecuteHelper";

    public static string AddInParameterConverter(string converterFullName, string dbTypeFullName, string clrTypeFullName)
        => $"AddInParameter<{converterFullName}, {dbTypeFullName}, {clrTypeFullName}>";

    public static string EnumCastValue(string underlyingFullName, bool isNullable, string valueExpression)
        => isNullable
            ? $"({valueExpression}.HasValue ? (object?)({underlyingFullName}){valueExpression}.Value : null)"
            : $"(object?)({underlyingFullName}){valueExpression}";

    public static string DbTypeSizeArgs(string? dbTypeExpression, int? size)
    {
        if (dbTypeExpression is null)
        {
            return SizeArg(size);
        }
        return size is { } sizeValue
            ? $", {dbTypeExpression}, {sizeValue.ToString(CultureInfo.InvariantCulture)}"
            : $", {dbTypeExpression}";
    }

    public static string SizeArg(int? size) =>
        size is { } sizeValue ? $", size: {sizeValue.ToString(CultureInfo.InvariantCulture)}" : string.Empty;

    public static string InParameter(string commandExpression, string nameExpression, string valueExpression, ValueBindingInfo binding)
    {
        var method = binding.Converter is { } converter
            ? AddInParameterConverter(converter.TypeFullName, converter.DbTypeFullName, converter.ClrTypeFullName)
            : "AddInParameter";
        var value = binding.EnumUnderlyingFullName is { } underlying
            ? EnumCastValue(underlying, binding.IsNullable, valueExpression)
            : valueExpression;
        return binding.Provider is { } provider
            ? $"(({provider.ParameterTypeFullName}){ExecuteHelper}.{method}({commandExpression}, {nameExpression}, {value}{SizeArg(binding.Size)})).{provider.PropertyName} = {provider.ValueExpression}"
            : $"{ExecuteHelper}.{method}({commandExpression}, {nameExpression}, {value}{DbTypeSizeArgs(binding.DbTypeExpression, binding.Size)})";
    }

    public static string ConvertedValue(string valueExpression, ValueBindingInfo binding)
    {
        if (binding.Converter is { } converter)
        {
            return binding.IsNullable
                ? $"({valueExpression}.HasValue ? (object?){converter.TypeFullName}.ToDb({valueExpression}.Value) : null)"
                : $"{converter.TypeFullName}.ToDb({valueExpression})";
        }
        return binding.EnumUnderlyingFullName is { } underlying
            ? EnumCastValue(underlying, binding.IsNullable, valueExpression)
            : valueExpression;
    }

    public static string StringLiteral(string value)
    {
        // 実行時の値を保ちつつ、C# の行終端文字や制御文字を安全なリテラル表現に変換する。
        // Preserve the runtime value while escaping C# line terminators and control characters.
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if ((ch < ' ') || (ch == '\u007F') || (ch == '\u0085') || (ch == '\u2028') || (ch == '\u2029'))
                    {
                        sb.Append("\\u").Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }
}
