namespace Smart.Data.Accessor.Generator.Tests;

public sealed class ValueBindingGeneratedCodeTests
{
    private const string Preamble = """
        using System;
        using System.Collections.Generic;
        using System.Data;
        using Smart.Data.Accessor.Attributes;
        using Smart.Data.Accessor.Converters;

        internal sealed class TicksConverter : IValueConverter<long, DateTime>
        {
            public static DateTime FromDb(long value) => new(value);
            public static long ToDb(DateTime value) => value.Ticks;
        }

        internal enum Status : byte
        {
            Active = 1
        }

        internal sealed class Entity
        {
            [Key]
            public long Id { get; set; }

            public DateTime CreatedAt { get; set; }

            [AnsiString]
            [SqlSize(20)]
            public string Code { get; set; } = string.Empty;
        }

        internal sealed class NameArgs
        {
            public string Name { get; set; } = string.Empty;
        }
        """;

    private const string ExecuteHelper = "global::Smart.Data.Accessor.Helpers.ExecuteHelper";

    [Fact]
    public void BuilderValueParameterUsesClassConverter()
    {
        var source = Preamble + """

            [DataAccessor]
            [TypeHandler(typeof(TicksConverter))]
            internal sealed partial class Accessor
            {
                [Delete(Table = "T")]
                [Execute]
                public partial int Delete(DateTime createdAt);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@createdAt\", createdAt);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderValueParameterUsesMemberConverter()
    {
        var source = Preamble + """

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(Table = "T")]
                [Execute]
                public partial int Delete([TypeHandler(typeof(TicksConverter))] DateTime createdAt);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@createdAt\", createdAt);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderValueParameterUsesAnsiStringAndSize()
    {
        var source = Preamble + """

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(Table = "T")]
                [Execute]
                public partial int Delete([AnsiString][SqlSize(20)] string code);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@code\", code, global::System.Data.DbType.AnsiString, 20);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderKeyParameterUsesColumnConverter()
    {
        var source = Preamble + """

            internal sealed class Stamp
            {
                [Key]
                [TypeHandler(typeof(TicksConverter))]
                public DateTime At { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(typeof(Stamp), Table = "T")]
                [Execute]
                public partial int Delete(DateTime at);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@at\", at);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderNullableKeyParameterUsesColumnConverter()
    {
        var source = Preamble + """

            internal sealed class Stamp
            {
                [Key]
                [TypeHandler(typeof(TicksConverter))]
                public DateTime At { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [SelectSingle(typeof(Stamp), Table = "T")]
                [QueryFirstOrDefault]
                public partial Stamp? Get(DateTime? at);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@at\", at);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderKeyParameterUsesColumnAnsiStringAndSize()
    {
        var source = Preamble + """

            internal sealed class Product
            {
                [Key]
                [AnsiString]
                [SqlSize(20)]
                public string Code { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(typeof(Product), Table = "T")]
                [Execute]
                public partial int Delete(string code);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@code\", code, global::System.Data.DbType.AnsiString, 20);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderParameterAttributesReplaceColumnAttributes()
    {
        var source = Preamble + """

            internal sealed class Product
            {
                [Key]
                [AnsiString]
                [SqlSize(20)]
                public string Code { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(typeof(Product), Table = "T")]
                [Execute]
                public partial int Delete([SqlSize(10)] string code);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@code\", code, size: 10);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderParameterOfOtherTypeKeepsOwnBinding()
    {
        var source = Preamble + """

            internal sealed class Stamp
            {
                [Key]
                [TypeHandler(typeof(TicksConverter))]
                public DateTime At { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(typeof(Stamp), Table = "T")]
                [Execute]
                public partial int Delete(long at);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@at\", at);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderParameterAfterKeysUsesColumnOfSameName()
    {
        var source = Preamble + """

            internal sealed class Product
            {
                [Key]
                public long Id { get; set; }

                [AnsiString]
                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(typeof(Product), Table = "T")]
                [Execute]
                public partial int Delete(long id, string name);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("DELETE FROM \\\"T\\\" WHERE \\\"Id\\\" = @id AND \\\"name\\\" = @name", text, StringComparison.Ordinal);
        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@name\", name, global::System.Data.DbType.AnsiString);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderInsertParameterUsesColumnOfSameName()
    {
        var source = Preamble + """

            internal sealed class Stamp
            {
                [Key]
                [TypeHandler(typeof(TicksConverter))]
                public DateTime At { get; set; }

                [AnsiString]
                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Stamp), Table = "T")]
                [Execute]
                public partial int Insert(DateTime at, string name);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@at\", at);", text, StringComparison.Ordinal);
        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@name\", name, global::System.Data.DbType.AnsiString);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderColumnUsesAnsiStringAndSize()
    {
        var source = Preamble + """

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@Code\", entity.Code, global::System.Data.DbType.AnsiString, 20);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderColumnUsesGenericDbType()
    {
        const string source = """
            using System.Data;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                [Key]
                public long Id { get; set; }

                [DbType<DbType>(DbType.AnsiString)]
                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@Name\", entity.Name, (global::System.Data.DbType)0);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderColumnUsesProviderDbType()
    {
        const string source = """
            using System.Data;
            using Smart.Data.Accessor.Attributes;

            namespace Microsoft.Data.SqlClient
            {
                internal sealed class SqlParameter : global::System.Data.Common.DbParameter
                {
                    public global::System.Data.SqlDbType SqlDbType { get; set; }
                    public override global::System.Data.DbType DbType { get; set; }
                    public override global::System.Data.ParameterDirection Direction { get; set; }
                    public override bool IsNullable { get; set; }
                    public override string ParameterName { get; set; } = "";
                    public override int Size { get; set; }
                    public override string SourceColumn { get; set; } = "";
                    public override bool SourceColumnNullMapping { get; set; }
                    public override object? Value { get; set; }
                    public override void ResetDbType()
                    {
                    }
                }
            }

            internal sealed class Entity
            {
                [Key]
                public long Id { get; set; }

                [DbType<SqlDbType>(SqlDbType.VarChar)]
                [SqlSize(20)]
                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"((global::Microsoft.Data.SqlClient.SqlParameter){ExecuteHelper}.AddInParameter(__cmd, \"@Name\", entity.Name, size: 20)).SqlDbType = (global::System.Data.SqlDbType)22;", text, StringComparison.Ordinal);
    }

    [Fact]
    public void InListElementUsesClassConverter()
    {
        var source = Preamble + """

            [DataAccessor]
            [TypeHandler(typeof(TicksConverter))]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(List<DateTime> values);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Delete", "delete from T where CreatedAt in /*@ values */(1)")).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameters(__sb, __cmd, \"@p0\", values, static (__c, __n, __v) => {ExecuteHelper}.AddInParameter<global::TicksConverter, long, global::System.DateTime>(__c, __n, __v));", text, StringComparison.Ordinal);
    }

    [Fact]
    public void InListMemberConverterAppliesToElement()
    {
        var source = Preamble + """

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete([TypeHandler(typeof(TicksConverter))] List<DateTime> values);
            }
            """;
        var sql = ("Accessor.Delete", "delete from T where CreatedAt in /*@ values */(1)");

        var text = GeneratorTestHelper.Run(source, sql).AllGeneratedText;

        Assert.Contains($"static (__c, __n, __v) => {ExecuteHelper}.AddInParameter<global::TicksConverter, long, global::System.DateTime>(__c, __n, __v)", text, StringComparison.Ordinal);
        Assert.Empty(GeneratorTestHelper.GetProblemIds(source, sql));
    }

    [Fact]
    public void InListElementCastsEnum()
    {
        var source = Preamble + """

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(List<Status> values);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Delete", "delete from T where Status in /*@ values */(1)")).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameters(__sb, __cmd, \"@p0\", values, static (__c, __n, __v) => {ExecuteHelper}.AddInParameter(__c, __n, (object?)(byte)__v));", text, StringComparison.Ordinal);
    }

    [Fact]
    public void InListElementUsesTypeMap()
    {
        var source = Preamble + """

            [DataAccessor]
            [TypeMap(typeof(string), DbType.AnsiString, Size = 50)]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(List<string> values);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Delete", "delete from T where Code in /*@ values */(1)")).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameters(__sb, __cmd, \"@p0\", values, (global::System.Data.DbType)0, 50);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void InListPassesSize()
    {
        var source = Preamble + """

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete([SqlSize(20)] List<string> values);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Delete", "delete from T where Code in /*@ values */(1)")).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameters(__sb, __cmd, \"@p0\", values, size: 20);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SizeWithoutDbTypeIsPassed()
    {
        var source = Preamble + """

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert([SqlSize(20)] string name);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T (Name) values (/*@ name */'')")).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@p0\", name, size: 20);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcedureOutputUsesConverter()
    {
        var source = Preamble + """

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("P")]
                [Execute]
                public partial void Run([Direction(ParameterDirection.Output)][TypeHandler(typeof(TicksConverter))] out DateTime at);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"__op_at = {ExecuteHelper}.AddOutParameter(__cmd, \"@at\", global::System.Data.DbType.Int64);", text, StringComparison.Ordinal);
        Assert.Contains($"at = __op_at.Value is null or global::System.DBNull ? default(global::System.DateTime)! : global::TicksConverter.FromDb({ExecuteHelper}.GetOutputValue<long>(__op_at)!);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SqlInputOutputUsesConverter()
    {
        var source = Preamble + """

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial void Touch([Direction(ParameterDirection.InputOutput)][TypeHandler(typeof(TicksConverter))] ref DateTime at);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Touch", "update T set CreatedAt = /*@ at */0")).AllGeneratedText;

        Assert.Contains($"__op_at = {ExecuteHelper}.AddInOutParameter(__cmd, \"@p0\", global::TicksConverter.ToDb(at), global::System.Data.DbType.Int64);", text, StringComparison.Ordinal);
        Assert.Contains($"at = __op_at.Value is null or global::System.DBNull ? default(global::System.DateTime)! : global::TicksConverter.FromDb({ExecuteHelper}.GetOutputValue<long>(__op_at)!);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcedureOutputUsesTypeMap()
    {
        var source = Preamble + """

            [DataAccessor]
            [TypeMap(typeof(string), DbType.AnsiString, Size = 50)]
            internal sealed partial class Accessor
            {
                [Procedure("P")]
                [Execute]
                public partial void Run([Direction(ParameterDirection.Output)] out string name);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"__op_name = {ExecuteHelper}.AddOutParameter(__cmd, \"@name\", (global::System.Data.DbType)0, 50);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcedurePocoPropertyUsesTypeMap()
    {
        var source = Preamble + """

            [DataAccessor]
            [TypeMap(typeof(string), DbType.AnsiString, Size = 50)]
            internal sealed partial class Accessor
            {
                [Procedure("P")]
                [Execute]
                public partial int Run(NameArgs args);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@Name\", args.Name, (global::System.Data.DbType)0, 50);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DottedReferenceDoesNotUseRootBinding()
    {
        var source = Preamble + """

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Touch([AnsiString] string name);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Touch", "update T set Size = /*@ name.Length */0")).AllGeneratedText;

        Assert.Contains($"{ExecuteHelper}.AddInParameter(__cmd, \"@p0\", name.Length);", text, StringComparison.Ordinal);
    }
}
