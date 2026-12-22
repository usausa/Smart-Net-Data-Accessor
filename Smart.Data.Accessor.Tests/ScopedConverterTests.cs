namespace Smart.Data.Accessor.Tests;

using System.Data;

using Smart.Data.Accessor.Tests.Accessors;
using Smart.Mock.Data;

// Converter scope chain: method / class / profile scope for [TypeHandler<>],
// plus writer-side ToDb and scalar-return FromDb. TicksConverter maps DateTime <-> Int64 ticks.
public sealed class ScopedConverterTests
{
    private static readonly DateTime Expected = new(2026, 6, 2, 9, 0, 0, DateTimeKind.Utc);

    private static MockDataReader TimestampReader() =>
        new(
            [new MockColumn(typeof(long), "Id"), new MockColumn(typeof(long), "CreatedAt")],
            new List<object[]> { new object[] { 7L, Expected.Ticks } });

    [Fact]
    public void ClassScopeConverterAppliesOnRead()
    {
        using var con = new MockDbConnection();
        con.SetupCommand(cmd => cmd.SetupResult(TimestampReader()));

        var entity = Assert.Single(new ClassScopeConverterAccessor().QueryAll(con));
        Assert.Equal(7L, entity.Id);
        Assert.Equal(Expected, entity.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, entity.CreatedAt.Kind);
    }

    [Fact]
    public void MethodScopeConverterAppliesOnRead()
    {
        using var con = new MockDbConnection();
        con.SetupCommand(cmd => cmd.SetupResult(TimestampReader()));

        var entity = Assert.Single(new MethodScopeConverterAccessor().QueryAll(con));
        Assert.Equal(Expected, entity.CreatedAt);
    }

    [Fact]
    public void ProfileScopeConverterAppliesOnRead()
    {
        using var con = new MockDbConnection();
        con.SetupCommand(cmd => cmd.SetupResult(TimestampReader()));

        var entity = Assert.Single(new ProfileScopeConverterAccessor().QueryAll(con));
        Assert.Equal(Expected, entity.CreatedAt);
    }

    [Fact]
    public void ClassScopeConverterAppliesOnWrite()
    {
        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x =>
            {
                // VALUES (id, createdAt): createdAt is the second bound parameter, written via ToDb.
                var parameter = (MockDbParameter)x.Parameters[1];
                Assert.Equal(Expected.Ticks, (long)parameter.Value!);
            };
            cmd.SetupResult(1);
        });

        Assert.Equal(1, new ClassScopeConverterAccessor().Insert(con, 7L, Expected));
    }

    [Fact]
    public void ClassScopeConverterAppliesOnScalarReturn()
    {
        using var con = new MockDbConnection();
        con.SetupCommand(cmd => cmd.SetupResult(Expected.Ticks));

        Assert.Equal(Expected, new ClassScopeConverterAccessor().MaxCreatedAt(con));
    }

    [Fact]
    public void ClassScopeConverterAppliesToInListElements()
    {
        var other = Expected.AddDays(1);

        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x =>
            {
                Assert.Equal(2, x.Parameters.Count);
                Assert.Equal(Expected.Ticks, (long)((MockDbParameter)x.Parameters[0]).Value!);
                Assert.Equal(other.Ticks, (long)((MockDbParameter)x.Parameters[1]).Value!);
            };
            cmd.SetupResult(2);
        });

        Assert.Equal(2, new ClassScopeConverterAccessor().DeleteIn(con, [Expected, other]));
    }

    [Fact]
    public void ClassScopeTypeMapSetsParameterDbType()
    {
        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x =>
            {
                var parameter = (MockDbParameter)x.Parameters[0];
                Assert.Equal(DbType.AnsiString, parameter.DbType);
            };
            cmd.SetupResult(1);
        });

        Assert.Equal(1, new TypeMapScopeAccessor().Insert(con, "Alice"));
    }

    [Fact]
    public void ClassScopeTypeMapSetsParameterSize()
    {
        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x =>
            {
                var parameter = (MockDbParameter)x.Parameters[0];
                Assert.Equal(DbType.AnsiString, parameter.DbType);
                Assert.Equal(50, parameter.Size);
            };
            cmd.SetupResult(1);
        });

        Assert.Equal(1, new TypeMapSizeAccessor().Insert(con, "Alice"));
    }
}
