namespace Smart.Data.Accessor.Helpers;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

[InterpolatedStringHandler]
public ref struct RawSqlInterpolatedStringHandler
{
    private StringBuilder.AppendInterpolatedStringHandler handler;

    public RawSqlInterpolatedStringHandler(int literalLength, int formattedCount, StringBuilder sql)
    {
        handler = new StringBuilder.AppendInterpolatedStringHandler(literalLength, formattedCount, sql, CultureInfo.InvariantCulture);
    }

    public void AppendLiteral(string value) => handler.AppendLiteral(value);

    public void AppendFormatted(string? value) => handler.AppendFormatted(value);

    public void AppendFormatted<T>(T value) => handler.AppendFormatted(value);

    public void AppendFormatted<T>(T value, string? format) => handler.AppendFormatted(value, format);

    public void AppendFormatted<T>(T value, int alignment) => handler.AppendFormatted(value, alignment);

    public void AppendFormatted<T>(T value, int alignment, string? format) => handler.AppendFormatted(value, alignment, format);

    public void AppendFormatted(ReadOnlySpan<char> value) => handler.AppendFormatted(value);

    public void AppendFormatted(ReadOnlySpan<char> value, int alignment, string? format = null) => handler.AppendFormatted(value, alignment, format);

    internal void AppendTo(StringBuilder sql) => sql.Append(CultureInfo.InvariantCulture, ref handler);
}
