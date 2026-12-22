namespace Smart.Data.Accessor.Tests;

using Smart.Data.Accessor.Tests.Accessors;
using Smart.Data.Accessor.Tests.Mock;
using Smart.Data.Accessor.Tests.Models;
using Smart.Mock.Data;

public sealed class DynamicSqlTests
{
    [Fact]
    public void ConditionalBlockOmittedWhenArgumentIsNull()
    {
        string? captured = null;
        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x => captured = x.CommandText;
            cmd.SetupResult(MockData.DataReader(
                new DataEntity { Id = 1, Name = "Alice", Type = 1, Kind = DataType.Small }));
        });

        var accessor = new DynamicAccessor();
        accessor.QueryByOptionalId(con, null);

        Assert.NotNull(captured);
        Assert.DoesNotContain("WHERE", captured, StringComparison.Ordinal);
    }

    [Fact]
    public void ConditionalBlockEmittedWhenArgumentPresent()
    {
        string? captured = null;
        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x => captured = x.CommandText;
            cmd.SetupResult(MockData.DataReader(
                new DataEntity { Id = 5, Name = "Bob", Type = 2, Kind = DataType.Large }));
        });

        var accessor = new DynamicAccessor();
        accessor.QueryByOptionalId(con, 5);

        Assert.NotNull(captured);
        Assert.Contains("WHERE Id >= @p0", captured, StringComparison.Ordinal);
    }

    [Fact]
    public void InClauseExpandsToOneParameterPerElement()
    {
        string? captured = null;
        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x => captured = x.CommandText;
            cmd.SetupResult(MockData.DataReader(
                new DataEntity { Id = 1, Name = "A", Type = 1, Kind = DataType.Small },
                new DataEntity { Id = 2, Name = "B", Type = 2, Kind = DataType.Large }));
        });

        var accessor = new DynamicAccessor();
        accessor.QueryByIds(con, [1L, 2L, 3L]);

        Assert.NotNull(captured);
        Assert.Contains("@p0_0", captured, StringComparison.Ordinal);
        Assert.Contains("@p0_2", captured, StringComparison.Ordinal);
    }

    [Fact]
    public void RawMarkerSubstitutesArgumentIntoSqlText()
    {
        string? captured = null;
        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x => captured = x.CommandText;
            cmd.SetupResult(MockData.DataReader(
                new DataEntity { Id = 1, Name = "Alice", Type = 1, Kind = DataType.Small }));
        });

        var accessor = new DynamicAccessor();
        accessor.QueryOrderBy(con, "Name DESC");

        // The value lands in the SQL text itself (the /*# sort */Id dummy column is replaced),
        // so no parameter is bound for it.
        Assert.NotNull(captured);
        Assert.EndsWith("ORDER BY Name DESC", captured, StringComparison.Ordinal);
        Assert.DoesNotContain("@p", captured, StringComparison.Ordinal);
    }

    [Fact]
    public void InClauseEmptyCollectionExpandsToNull()
    {
        string? captured = null;
        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x => captured = x.CommandText;
            cmd.SetupResult(MockData.EmptyDataReader());
        });

        var accessor = new DynamicAccessor();
        accessor.QueryByIds(con, Array.Empty<long>());

        Assert.NotNull(captured);
        Assert.Contains("(NULL)", captured, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertyNameBindsPropertyOfObjectArgument()
    {
        using var con = new MockDbConnection();
        con.SetupCommand(static cmd =>
        {
            cmd.Executing = static x =>
            {
                Assert.Equal("SELECT Id, Name, Type, Kind FROM Data WHERE Type = @p0 AND Name = @p1", x.CommandText);
                Assert.Equal(2, x.Parameters.Count);
                Assert.Equal(2, x.Parameters[0].Value);
                Assert.Equal("Bob", x.Parameters[1].Value);
            };
            cmd.SetupResult(MockData.DataReader(
                new DataEntity { Id = 5, Name = "Bob", Type = 2, Kind = DataType.Large }));
        });

        var accessor = new DynamicAccessor();
        var list = accessor.QueryByFilter(con, new DataFilter { Type = 2, Name = "Bob" });

        Assert.Single(list);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("Bob", true)]
    public void ScriptHelperConditionSelectsBlock(string? name, bool filtered)
    {
        string? captured = null;
        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x => captured = x.CommandText;
            cmd.SetupResult(MockData.EmptyDataReader());
        });

        var accessor = new DynamicAccessor();
        accessor.QueryByOptionalName(con, name);

        Assert.NotNull(captured);
        Assert.Equal(filtered, captured.Contains("WHERE Name = @p0", StringComparison.Ordinal));
    }
}
