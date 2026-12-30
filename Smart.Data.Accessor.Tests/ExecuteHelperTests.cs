namespace Smart.Data.Accessor.Tests;

using System.Data;
using System.Globalization;
using System.Numerics;
using System.Text;

using Smart.Data.Accessor.Helpers;
using Smart.Data.Accessor.Tests.Mock;
using Smart.Data.Accessor.Tests.Models;
using Smart.Mock.Data;

// 生成コードが呼ぶ runtime ヘルパー ExecuteHelper を MockDB の DbCommand/DbParameter/DbDataReader に
// 対して直接検証する。値変換(ConvertScalar / GetValue / GetOutputValue)とパラメータ束縛
// (AddIn/Out/InOut/ReturnValue、null/DBNull/enum/DbType/Size、IN-list 展開)を網羅。
public sealed class ExecuteHelperTests
{
    private static List<object[]> Rows(params object[][] rows) => [.. rows];

    // ---- ConvertScalar ----

    [Fact]
    public void ConvertScalarReturnsDefaultForNullAndDbNull()
    {
        Assert.Equal(0, ExecuteHelper.ConvertScalar<int>(null));
        Assert.Equal(0, ExecuteHelper.ConvertScalar<int>(DBNull.Value));
        Assert.Null(ExecuteHelper.ConvertScalar<string>(DBNull.Value));
    }

    [Fact]
    public void ConvertScalarReturnsTypedValueDirectly() => Assert.Equal(42, ExecuteHelper.ConvertScalar<int>(42));

    [Fact]
    public void ConvertScalarConvertsNumericType() => Assert.Equal(42L, ExecuteHelper.ConvertScalar<long>(42));

    [Fact]
    public void ConvertScalarConvertsEnum() => Assert.Equal(DataType.Large, ExecuteHelper.ConvertScalar<DataType>(2));

    // ---- GetValue (typed-reader fallback) ----

    [Fact]
    public void GetValueReturnsTypedValue()
    {
        using var reader = new MockDataReader([new MockColumn(typeof(long), "V")], Rows([5L]));
        reader.Read();
        Assert.Equal(5L, ExecuteHelper.GetValue<long>(reader, 0));
    }

    [Fact]
    public void GetValueConvertsNumericType()
    {
        using var reader = new MockDataReader([new MockColumn(typeof(int), "V")], Rows([42]));
        reader.Read();
        Assert.Equal(42L, ExecuteHelper.GetValue<long>(reader, 0));
    }

    [Fact]
    public void GetValueConvertsEnum()
    {
        using var reader = new MockDataReader([new MockColumn(typeof(int), "V")], Rows([2]));
        reader.Read();
        Assert.Equal(DataType.Large, ExecuteHelper.GetValue<DataType>(reader, 0));
    }

    [Fact]
    public void GetValueReturnsDefaultForDbNull()
    {
        using var reader = new MockDataReader([new MockColumn(typeof(long), "V")], Rows([DBNull.Value]));
        reader.Read();
        Assert.Equal(0L, ExecuteHelper.GetValue<long>(reader, 0));
    }

    // ---- GetOutputValue ----

    [Fact]
    public void GetOutputValueReturnsValueConvertEnumOrDefault()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();
        var parameter = cmd.CreateParameter();

        parameter.Value = 42;
        Assert.Equal(42, ExecuteHelper.GetOutputValue<int>(parameter));

        parameter.Value = 42;
        Assert.Equal(42L, ExecuteHelper.GetOutputValue<long>(parameter));   // int → long

        parameter.Value = 2;
        Assert.Equal(DataType.Large, ExecuteHelper.GetOutputValue<DataType>(parameter));

        parameter.Value = DBNull.Value;
        Assert.Equal(0, ExecuteHelper.GetOutputValue<int>(parameter));
    }

    // ---- AddInParameter (+ AssignValue paths) ----

    [Fact]
    public void AddInParameterBindsValueDirectionAndAddsToCommand()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();

        var parameter = ExecuteHelper.AddInParameter(cmd, "@p", 42);

        Assert.Equal("@p", parameter.ParameterName);
        Assert.Equal(ParameterDirection.Input, parameter.Direction);
        Assert.Equal(42, parameter.Value);
        Assert.Single(cmd.Parameters);
    }

    [Fact]
    public void AddInParameterNullBindsDbNull()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();

        var parameter = ExecuteHelper.AddInParameter(cmd, "@p", null);

        Assert.Equal(DBNull.Value, parameter.Value);
    }

    [Fact]
    public void AddInParameterEnumBindsUnderlyingValue()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();

        var parameter = ExecuteHelper.AddInParameter(cmd, "@p", DataType.Large);

        Assert.Equal(2, parameter.Value);   // enum → underlying int (AssignValue)
    }

    [Fact]
    public void AddInParameterAppliesDbTypeAndSize()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();

        var parameter = ExecuteHelper.AddInParameter(cmd, "@p", "abc", DbType.AnsiString, 16);

        Assert.Equal(DbType.AnsiString, parameter.DbType);
        Assert.Equal(16, parameter.Size);
    }

    // ---- AddInParameters (IN-list expansion) ----

#pragma warning disable CA1861
    [Fact]
    public void AddInParametersExpandsListValuesIntoMarkers()
    {
        // An array is IReadOnlyList<T> and exercises the indexed fast path.
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();
        var sb = new StringBuilder();

        ExecuteHelper.AddInParameters(sb, cmd, "@p", new[] { 1, 2, 3 });

        Assert.Equal("(@p_0,@p_1,@p_2)", sb.ToString());
        Assert.Equal(3, cmd.Parameters.Count);
    }
#pragma warning restore CA1861

    [Fact]
    public void AddInParametersExpandsEnumerableValuesIntoMarkers()
    {
        // A pure IEnumerable<T> (iterator) exercises the enumerator path.
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();
        var sb = new StringBuilder();

        ExecuteHelper.AddInParameters(sb, cmd, "@p", Values(1, 2, 3));

        Assert.Equal("(@p_0,@p_1,@p_2)", sb.ToString());
        Assert.Equal(3, cmd.Parameters.Count);
    }

    [Fact]
    public void AddInParametersNullOrEmptyAppendsNullToken()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();
        var sb = new StringBuilder();

        ExecuteHelper.AddInParameters<int>(sb, cmd, "@p", null);
        Assert.Equal("(NULL)", sb.ToString());

        sb.Clear();
        ExecuteHelper.AddInParameters(sb, cmd, "@p", Array.Empty<int>());
        Assert.Equal("(NULL)", sb.ToString());

        sb.Clear();
        ExecuteHelper.AddInParameters(sb, cmd, "@p", Values<int>());
        Assert.Equal("(NULL)", sb.ToString());

        Assert.Empty(cmd.Parameters);
    }

    private static IEnumerable<T> Values<T>(params T[] values)
    {
        foreach (var value in values)
        {
            yield return value;
        }
    }

    [Fact]
    public void AddInParametersSetsDbTypeAndSize()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();
        var sb = new StringBuilder();

        ExecuteHelper.AddInParameters(sb, cmd, "@p", Values("a", "b"), DbType.AnsiString, 20);

        Assert.Equal("(@p_0,@p_1)", sb.ToString());
        Assert.All(cmd.Parameters.Cast<MockDbParameter>(), static x =>
        {
            Assert.Equal(DbType.AnsiString, x.DbType);
            Assert.Equal(20, x.Size);
        });
    }

    [Fact]
    public void AddInParametersBindsEachValue()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();
        var sb = new StringBuilder();

        ExecuteHelper.AddInParameters(sb, cmd, "@p", Values(1, 2), static (c, n, v) => ExecuteHelper.AddInParameter(c, n, v * 10L));

        Assert.Equal("(@p_0,@p_1)", sb.ToString());
        Assert.Equal([10L, 20L], cmd.Parameters.Cast<MockDbParameter>().Select(static x => (long)x.Value!));
    }

    // ---- AddOutParameter / AddInOutParameter / AddReturnValueParameter ----

    [Fact]
    public void AddOutParameterSetsOutputDirectionDbTypeAndSize()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();

        var parameter = ExecuteHelper.AddOutParameter(cmd, "@o", DbType.Int32, 4);

        Assert.Equal(ParameterDirection.Output, parameter.Direction);
        Assert.Equal(DbType.Int32, parameter.DbType);
        Assert.Equal(4, parameter.Size);
    }

    [Fact]
    public void AddInOutParameterSetsValueDirectionAndDbType()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();

        var parameter = ExecuteHelper.AddInOutParameter(cmd, "@io", 7, DbType.Int32);

        Assert.Equal(ParameterDirection.InputOutput, parameter.Direction);
        Assert.Equal(7, parameter.Value);
        Assert.Equal(DbType.Int32, parameter.DbType);
    }

    [Fact]
    public void AddInOutParameterNullBindsDbNull()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();

        var parameter = ExecuteHelper.AddInOutParameter(cmd, "@io", null, DbType.Int32);

        Assert.Equal(DBNull.Value, parameter.Value);
    }

    [Fact]
    public void AddReturnValueParameterSetsReturnValueDirection()
    {
        using var con = new MockDbConnection();
        var cmd = con.CreateCommand();

        var parameter = ExecuteHelper.AddReturnValueParameter(cmd, "@rv", DbType.Int32);

        Assert.Equal(ParameterDirection.ReturnValue, parameter.Direction);
        Assert.Equal(DbType.Int32, parameter.DbType);
    }

    // ---- Date / time ----

    private static readonly DateOnly Date = new(2026, 12, 29);

    private static readonly TimeOnly Time = new(10, 20, 30);

    private static readonly DateTimeOffset Offset = new(2026, 12, 29, 10, 20, 30, TimeSpan.Zero);

    [Fact]
    public void GetValueReadsDateAndTimeByFieldValue()
    {
        using var date = new FieldValueDataReader(Date.ToDateTime(TimeOnly.MinValue), Date);
        Assert.Equal(Date, ExecuteHelper.GetValue<DateOnly>(date, 0));
        Assert.Equal(Date, ExecuteHelper.GetValue<DateOnly?>(date, 0));

        using var time = new FieldValueDataReader(Time.ToTimeSpan(), Time);
        Assert.Equal(Time, ExecuteHelper.GetValue<TimeOnly>(time, 0));
        Assert.Equal(Time, ExecuteHelper.GetValue<TimeOnly?>(time, 0));

        using var offset = new FieldValueDataReader(new DateTime(2026, 12, 29, 1, 2, 3), Offset);
        Assert.Equal(Offset, ExecuteHelper.GetValue<DateTimeOffset>(offset, 0));
        Assert.Equal(Offset, ExecuteHelper.GetValue<DateTimeOffset?>(offset, 0));

        using var span = new FieldValueDataReader(Time, Time.ToTimeSpan());
        Assert.Equal(Time.ToTimeSpan(), ExecuteHelper.GetValue<TimeSpan>(span, 0));
        Assert.Equal(Time.ToTimeSpan(), ExecuteHelper.GetValue<TimeSpan?>(span, 0));
    }

    [Fact]
    public void ConvertScalarConvertsDateAndTime()
    {
        Assert.Equal(Date, ExecuteHelper.ConvertScalar<DateOnly>(new DateTime(2026, 12, 29)));
        Assert.Equal(Date, ExecuteHelper.ConvertScalar<DateOnly?>(new DateTime(2026, 12, 29)));
        Assert.Equal(Date, ExecuteHelper.ConvertScalar<DateOnly>("2026-12-29"));
        Assert.Equal(Time, ExecuteHelper.ConvertScalar<TimeOnly>(new TimeSpan(10, 20, 30)));
        Assert.Equal(Time, ExecuteHelper.ConvertScalar<TimeOnly>("10:20:30"));
        Assert.Equal(Offset, ExecuteHelper.ConvertScalar<DateTimeOffset>(new DateTime(2026, 12, 29, 10, 20, 30, DateTimeKind.Utc)));
        Assert.Equal(TimeSpan.Zero, ExecuteHelper.ConvertScalar<DateTimeOffset>("2026-12-29 10:20:30").Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 10, 20, 30, TimeSpan.FromHours(9)), ExecuteHelper.ConvertScalar<DateTimeOffset>("2026-12-29 10:20:30+09:00"));
        Assert.Equal(new TimeSpan(10, 20, 30), ExecuteHelper.ConvertScalar<TimeSpan>(Time));
        Assert.Equal(new TimeSpan(10, 20, 30), ExecuteHelper.ConvertScalar<TimeSpan?>("10:20:30"));
    }

    [Fact]
    public void ConvertScalarThrowsWhenDateOrTimeWouldLoseInformation()
    {
        Assert.Throws<InvalidCastException>(static () => ExecuteHelper.ConvertScalar<DateOnly>(new DateTime(2026, 12, 29, 1, 0, 0)));
        Assert.Throws<InvalidCastException>(static () => ExecuteHelper.ConvertScalar<DateTimeOffset>(new DateTime(2026, 12, 29)));
        Assert.Throws<InvalidCastException>(static () => ExecuteHelper.ConvertScalar<TimeOnly>(new DateTime(2026, 12, 29)));
    }

    // ---- AppendRaw ----

    [Theory]
    [InlineData("ja-JP")]
    [InlineData("de-DE")]
    [InlineData("sv-SE")]
    [InlineData("ar-SA")]
    public void AppendRawIsCultureInvariant(string culture)
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var sql = new StringBuilder();
            ExecuteHelper.AppendRaw(sql, 1.5);
            ExecuteHelper.AppendRaw(sql, '|');
            ExecuteHelper.AppendRaw(sql, -1.5m);
            ExecuteHelper.AppendRaw(sql, "|");
            ExecuteHelper.AppendRaw(sql, -1);
            ExecuteHelper.AppendRaw(sql, "|".AsSpan());
            ExecuteHelper.AppendRaw(sql, (int?)-2);
            ExecuteHelper.AppendRaw(sql, "|".ToCharArray());
            ExecuteHelper.AppendRaw(sql, Date);
            ExecuteHelper.AppendRaw(sql, new StringBuilder("|"));
            ExecuteHelper.AppendRaw(sql, DataType.Large);
            ExecuteHelper.AppendRaw(sql, true);
            var text = "a";
            ExecuteHelper.AppendRaw(sql, $"|{-2.5}|{-3,4}|{1.5:F2}|{text}|{"b".AsSpan()}");
            ExecuteHelper.AppendRaw(sql, "|");
            ExecuteHelper.AppendRaw(sql, (object)-1.5);
            ExecuteHelper.AppendRaw(sql, (object)-4);
            ExecuteHelper.AppendRaw(sql, (object)-5L);
            ExecuteHelper.AppendRaw(sql, (object)"c");
            ExecuteHelper.AppendRaw(sql, (string?)null);
            ExecuteHelper.AppendRaw(sql, (int?)null);
            ExecuteHelper.AppendRaw(sql, (object?)null);

            Assert.Equal("1.5|-1.5|-1|-2|12/29/2026|LargeTrue|-2.5|  -3|1.50|a|b|-1.5-4-5c", sql.ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void AppendRawAppendsIntegerLimits()
    {
        var sql = new StringBuilder();

        ExecuteHelper.AppendRaw(sql, Int32.MinValue);
        sql.Append('|');
        ExecuteHelper.AppendRaw(sql, Int64.MinValue);
        sql.Append('|');
        ExecuteHelper.AppendRaw(sql, SByte.MinValue);
        sql.Append('|');
        ExecuteHelper.AppendRaw(sql, Int16.MinValue);
        sql.Append('|');
        ExecuteHelper.AppendRaw(sql, Byte.MaxValue);
        sql.Append('|');
        ExecuteHelper.AppendRaw(sql, UInt16.MaxValue);
        sql.Append('|');
        ExecuteHelper.AppendRaw(sql, UInt32.MaxValue);
        sql.Append('|');
        ExecuteHelper.AppendRaw(sql, UInt64.MaxValue);
        sql.Append('|');
        ExecuteHelper.AppendRaw(sql, BigInteger.Pow(10, 200));

        Assert.Equal("-2147483648|-9223372036854775808|-128|-32768|255|65535|4294967295|18446744073709551615|1" + new string('0', 200), sql.ToString());
    }
}
