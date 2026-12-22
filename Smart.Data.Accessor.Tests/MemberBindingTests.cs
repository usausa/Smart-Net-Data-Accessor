namespace Smart.Data.Accessor.Tests;

using System.Data;

using Smart.Data.Accessor.Tests.Accessors;
using Smart.Data.Accessor.Tests.Models;
using Smart.Mock.Data;

public sealed class MemberBindingTests
{
    private static readonly DateTime Expected = new(2026, 6, 2, 9, 0, 0, DateTimeKind.Utc);

    private static MockDbConnection CreateConnection(Action<MockDbParameter, MockDbParameter> assert)
    {
        var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x => assert((MockDbParameter)x.Parameters[0], (MockDbParameter)x.Parameters[1]);
            cmd.SetupResult(1);
        });
        return con;
    }

    [Fact]
    public void PropertyConverterAppliesToMemberReference()
    {
        using var con = CreateConnection(static (_, createdAt) => Assert.Equal(Expected.Ticks, (long)createdAt.Value!));

        Assert.Equal(1, new MemberBindingAccessor().Insert(con, new TimestampEntity { Id = 7L, CreatedAt = Expected }));
    }

    [Fact]
    public void PropertyConverterAppliesToImplicitReference()
    {
        using var con = CreateConnection(static (_, createdAt) => Assert.Equal(Expected.Ticks, (long)createdAt.Value!));

        Assert.Equal(1, new MemberBindingAccessor().InsertImplicit(con, new TimestampEntity { Id = 7L, CreatedAt = Expected }));
    }

    [Fact]
    public void ClassScopeConverterAppliesToMemberReference()
    {
        using var con = CreateConnection(static (_, createdAt) => Assert.Equal(Expected.Ticks, (long)createdAt.Value!));

        Assert.Equal(1, new ScopedMemberBindingAccessor().Insert(con, new PlainTimestampEntity { Id = 7L, CreatedAt = Expected }));
    }

    [Fact]
    public void ClassScopeTypeMapAppliesToMemberReference()
    {
        using var con = CreateConnection(static (name, kind) =>
        {
            Assert.Equal(DbType.AnsiString, name.DbType);
            Assert.Equal(2, kind.Value);
        });

        Assert.Equal(1, new ScopedMemberBindingAccessor().InsertData(con, new DataEntity { Name = "Alice", Kind = DataType.Large }));
    }
}
