namespace Smart.Data.Accessor.Tests;

using System.Data;

using Smart.Data.Accessor.Tests.Accessors;
using Smart.Mock.Data;

// Phase R3: Builder-side property-scope [DbType] (F3) and class-scope [TypeHandler<>] (R2 carryover).
public sealed class BuilderScopeTests
{
    [Fact]
    public void BuilderAppliesPropertyDbTypeAndClassScopeConverter()
    {
        var created = new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc);

        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x =>
            {
                // Columns are emitted in property declaration order: Id, Name, CreatedAt.
                var nameParam = (MockDbParameter)x.Parameters[1];
                Assert.Equal("@Name", nameParam.ParameterName);
                Assert.Equal(DbType.AnsiString, nameParam.DbType);   // F3: property-scope [DbType]

                var createdParam = (MockDbParameter)x.Parameters[2];
                Assert.Equal("@CreatedAt", createdParam.ParameterName);
                Assert.Equal(created.Ticks, (long)createdParam.Value!);   // class-scope TicksConverter.ToDb
            };
            cmd.SetupResult(1);
        });

        var affected = new BuilderScopeAccessor().Insert(
            con,
            new BuilderScopeEntity { Id = 1, Name = "Alice", CreatedAt = created });

        Assert.Equal(1, affected);
    }

    [Fact]
    public void BuilderValueParameterUsesClassScopeConverter()
    {
        var created = new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc);

        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x =>
            {
                var parameter = Assert.Single(x.Parameters.Cast<MockDbParameter>());
                Assert.Equal("@createdAt", parameter.ParameterName);
                Assert.Equal(created.Ticks, (long)parameter.Value!);
            };
            cmd.SetupResult(1);
        });

        Assert.Equal(1, new BuilderScopeAccessor().DeleteByCreatedAt(con, created));
    }

    [Fact]
    public void BuilderKeyParameterUsesColumnBinding()
    {
        var at = new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc);

        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x =>
            {
                Assert.Equal("DELETE FROM \"Keys\" WHERE \"At\" = @at AND \"Code\" = @code", x.CommandText);

                var atParam = (MockDbParameter)x.Parameters[0];
                Assert.Equal("@at", atParam.ParameterName);
                Assert.Equal(at.Ticks, (long)atParam.Value!);

                var codeParam = (MockDbParameter)x.Parameters[1];
                Assert.Equal("@code", codeParam.ParameterName);
                Assert.Equal(DbType.AnsiString, codeParam.DbType);
                Assert.Equal(20, codeParam.Size);
            };
            cmd.SetupResult(1);
        });

        Assert.Equal(1, new BuilderKeyAccessor().Delete(con, at, "A1"));
    }

    [Fact]
    public void BuilderSelectSingleKeyParameterUsesColumnBinding()
    {
        var at = new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc);

        using var con = new MockDbConnection();
        con.SetupCommand(cmd =>
        {
            cmd.Executing = x =>
            {
                Assert.Equal("SELECT \"At\", \"Code\" FROM \"Keys\" WHERE \"At\" = @at AND \"Code\" = @code", x.CommandText);
                Assert.Equal(at.Ticks, (long)((MockDbParameter)x.Parameters[0]).Value!);
                Assert.Equal(DbType.AnsiString, ((MockDbParameter)x.Parameters[1]).DbType);
            };
            cmd.SetupResult(new MockDataReader(
                [new MockColumn(typeof(long), "At"), new MockColumn(typeof(string), "Code")],
                [[at.Ticks, "A1"]]));
        });

        var entity = new BuilderKeyAccessor().Get(con, at, "A1");

        Assert.NotNull(entity);
        Assert.Equal(at, entity.At);
        Assert.Equal("A1", entity.Code);
    }
}
