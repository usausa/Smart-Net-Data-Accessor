namespace Smart.Data.Accessor.Generator.Tests;

// POCO-argument parameter aggregation for [Procedure] / [DirectSql] — properties expand
// into DB parameters (default Input), [Direction(Output/InputOutput)] properties are written back
// into the same POCO object. Verified on the generated source (SQLite can't run stored procs).
public sealed class ProcedurePocoGeneratedCodeTests
{
    [Fact]
    public void AsyncProcedurePocoArgExpandsAndWritesBack()
    {
        const string source = """
            using System.Data;
            using System.Threading;
            using System.Threading.Tasks;
            using Smart.Data.Accessor.Attributes;

            internal sealed class FooArgs
            {
                public int CategoryId { get; set; }
                [Direction(ParameterDirection.Output)] public int Count { get; set; }
                [Direction(ParameterDirection.InputOutput)] public int Total { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("usp_Foo")]
                [Execute]
                public partial Task Foo(FooArgs args, CancellationToken cancellation);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("CommandType.StoredProcedure", text, StringComparison.Ordinal);
        // Input property → AddInParameter from args.CategoryId.
        Assert.Contains("AddInParameter(__cmd, \"@CategoryId\", args.CategoryId", text, StringComparison.Ordinal);
        // Output / InputOutput properties → AddOut/AddInOut, with the DbType inferred from the CLR
        // type (int → Int32) so SQL Server doesn't create a sql_variant OUT parameter.
        Assert.Contains("AddOutParameter(__cmd, \"@Count\", global::System.Data.DbType.Int32", text, StringComparison.Ordinal);
        Assert.Contains("AddInOutParameter(__cmd, \"@Total\", args.Total, global::System.Data.DbType.Int32", text, StringComparison.Ordinal);
        // Write-back into the same POCO object (after the async execute).
        Assert.Contains("args.Count = global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<int>(", text, StringComparison.Ordinal);
        Assert.Contains("args.Total = global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<int>(", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SyncProcedureMixesScalarAndPocoArgs()
    {
        const string source = """
            using System.Data;
            using Smart.Data.Accessor.Attributes;

            internal sealed class OutBag
            {
                [Direction(ParameterDirection.Output)] public long NewId { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("usp_Ins")]
                [Execute]
                public partial void Insert(string name, OutBag bag);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        // Scalar input arg + POCO output property mixed.
        Assert.Contains("AddInParameter(__cmd, \"@name\", name", text, StringComparison.Ordinal);
        Assert.Contains("AddOutParameter(__cmd, \"@NewId\"", text, StringComparison.Ordinal);
        Assert.Contains("bag.NewId = global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<long>(", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DirectSqlPocoArgExpands()
    {
        const string source = """
            using System.Data;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Bag
            {
                public int Id { get; set; }
                [Direction(ParameterDirection.Output)] public int Affected { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [DirectSql]
                [Execute]
                public partial void Run(string sql, Bag bag);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@Id\", bag.Id", text, StringComparison.Ordinal);
        Assert.Contains("AddOutParameter(__cmd, \"@Affected\"", text, StringComparison.Ordinal);
        Assert.Contains("bag.Affected = global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<int>(", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DirectSqlPocoArgExpandsBaseClassProperties()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal abstract class BagBase
            {
                public int TenantId { get; set; }
            }

            internal sealed class Bag : BagBase
            {
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [DirectSql]
                [Execute]
                public partial void Run(string sql, Bag bag);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@TenantId\", bag.TenantId", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@Id\", bag.Id", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SyncProcedureScalarReturnMapsReturnValue()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("usp_Calc")]
                [ExecuteScalar]
                public partial int Calc(int input);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        // A scalar return maps the proc RETURN value (auto-added ReturnValue parameter).
        Assert.Contains("AddReturnValueParameter(__cmd, \"@__ReturnValue\"", text, StringComparison.Ordinal);
        Assert.Contains("__cmd.ExecuteNonQuery();", text, StringComparison.Ordinal);
        Assert.Contains("return global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<int>(__returnValue)!;", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcedureTypeHandlerParameterBindsViaConverter()
    {
        // 改善2: a [TypeHandler<>] scalar parameter on a [Procedure] binds the input via the converter.
        // After the converter-sharing overload (P8 core) it emits AddInParameter<TConverter, TDb, TClr>
        // and the gen-time TicksConverter.ToDb(...) value expression disappears.
        const string source = """
            using System;
            using Smart.Data.Accessor.Attributes;
            using Smart.Data.Accessor.Converters;

            internal sealed class TicksConverter : IValueConverter<long, DateTime>
            {
                public static DateTime FromDb(long value) => new(value, DateTimeKind.Utc);
                public static long ToDb(DateTime value) => value.Ticks;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("usp_Save")]
                [Execute]
                public partial int Save([TypeHandler(typeof(TicksConverter))] System.DateTime at);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("AddInParameter<global::TicksConverter, ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("global::TicksConverter.ToDb(at)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PocoPropertyTypeHandlerBindsViaConverter()
    {
        // 改善2: a [TypeHandler<>] INPUT property of a POCO [Procedure] argument binds via the overload.
        const string source = """
            using System;
            using Smart.Data.Accessor.Attributes;
            using Smart.Data.Accessor.Converters;

            internal sealed class TicksConverter : IValueConverter<long, DateTime>
            {
                public static DateTime FromDb(long value) => new(value, DateTimeKind.Utc);
                public static long ToDb(DateTime value) => value.Ticks;
            }

            internal sealed class Bag
            {
                public int Id { get; set; }
                [TypeHandler(typeof(TicksConverter))]
                public DateTime At { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("usp_Save")]
                [Execute]
                public partial int Save(Bag bag);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("AddInParameter<global::TicksConverter, ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("global::TicksConverter.ToDb(bag.At)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AsyncProcedureScalarReturnMapsReturnValue()
    {
        const string source = """
            using System.Threading;
            using System.Threading.Tasks;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("usp_Calc")]
                [Execute]
                public partial Task<int> Calc(int input, CancellationToken cancellation);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("AddReturnValueParameter(__cmd, \"@__ReturnValue\"", text, StringComparison.Ordinal);
        Assert.Contains("await __cmd.ExecuteNonQueryAsync(", text, StringComparison.Ordinal);
        Assert.Contains("return global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<int>(__returnValue)!;", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ParameterNameAttributeNamesProcedureParameter()
    {
        const string source = """
            using System.Data;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("usp_Calc")]
                [Execute]
                public partial void Calc([Name("user_id")] int userId, [Name("row_count")][Direction(ParameterDirection.Output)] out int rowCount, [Name("")] int other);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@user_id\", userId", text, StringComparison.Ordinal);
        Assert.Contains("AddOutParameter(__cmd, \"@row_count\"", text, StringComparison.Ordinal);
        Assert.Contains("rowCount = global::Smart.Data.Accessor.Helpers.ExecuteHelper.GetOutputValue<int>(__op_rowCount)", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@other\", other", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ParameterNameAttributeNamesDirectSqlParameter()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [DirectSql]
                [Execute]
                public partial int Run(string sql, [Name("user_id")] int userId);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@user_id\", userId", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Execute", "int", true)]
    [InlineData("ExecuteScalar", "int", true)]
    [InlineData("ExecuteScalar", "System.Threading.Tasks.ValueTask<int>", true)]
    [InlineData("QueryFirstOrDefault", "Entity?", false)]
    [InlineData("QueryFirstOrDefault", "System.Threading.Tasks.ValueTask<Entity?>", false)]
    public void ReturnValueParameterIsAddedOnlyForExecute(string attribute, string returnType, bool expected)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("usp_Calc")]
                [{{attribute}}]
                public partial {{returnType}} Calc(int input);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Equal(expected, text.Contains("AddReturnValueParameter(", StringComparison.Ordinal));
    }
}
