namespace Smart.Data.Accessor.Generator.Tests;

public sealed class ImplicitPropertyGeneratedCodeTests
{
    private const string QuerySource = """
        using System.Collections.Generic;
        using Smart.Data.Accessor.Attributes;

        internal sealed class Address
        {
            public string? City { get; set; }
        }

        internal sealed class Param
        {
            public string? Code { get; set; }

            public string? Name { get; set; }

            public Address? Address { get; set; }

            public IEnumerable<long>? Ids { get; set; }
        }

        internal sealed class Row
        {
            public string? Code { get; set; }
        }

        [DataAccessor]
        internal sealed partial class Accessor
        {
            [Query]
            public partial IReadOnlyList<Row> Query(Param parameter);
        }
        """;

    [Fact]
    public void PropertyNameBindsToPropertyOfObjectParameter()
    {
        var sql = ("Accessor.Query", "select Code from T where Code = /*@ Code */'x'");

        var text = GeneratorTestHelper.Run(QuerySource, sql).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", parameter.Code)", text, StringComparison.Ordinal);
        Assert.Empty(GeneratorTestHelper.GetProblemIds(QuerySource, sql));
    }

    [Fact]
    public void PropertyPathBindsToPropertyOfObjectParameter()
    {
        var sql = ("Accessor.Query", "select Code from T where City = /*@ Address.City */'x'");

        var text = GeneratorTestHelper.Run(QuerySource, sql).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", parameter.Address.City)", text, StringComparison.Ordinal);
        Assert.Empty(GeneratorTestHelper.GetProblemIds(QuerySource, sql));
    }

    [Fact]
    public void MultipleValuesBindToPropertyOfObjectParameter()
    {
        var sql = ("Accessor.Query", "select Code from T where Id in /*@ Ids */(1, 2)");

        var text = GeneratorTestHelper.Run(QuerySource, sql).AllGeneratedText;

        Assert.Contains("AddInParameters(__sb, __cmd, \"@p0\", parameter.Ids)", text, StringComparison.Ordinal);
        Assert.Empty(GeneratorTestHelper.GetProblemIds(QuerySource, sql));
    }

    [Fact]
    public void InlineSqlBindsToPropertyOfObjectParameter()
    {
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Param
            {
                public string? Code { get; set; }
            }

            internal sealed class Row
            {
                public string? Code { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                [Sql("select Code from T where Code = /*@ Code */'x'")]
                public partial IReadOnlyList<Row> Query(Param parameter);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", parameter.Code)", text, StringComparison.Ordinal);
        Assert.Empty(GeneratorTestHelper.GetProblemIds(source));
    }

    [Fact]
    public void MethodParameterTakesPrecedenceOverProperty()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Param
            {
                public string? Code { get; set; }

                public string? Name { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(string Code, Param parameter);
            }
            """;
        var sql = ("Accessor.Update", "update T set Name = /*@ Name */'a' where Code = /*@ Code */'x'");

        var text = GeneratorTestHelper.Run(source, sql).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", parameter.Name)", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p1\", Code)", text, StringComparison.Ordinal);
        Assert.Empty(GeneratorTestHelper.GetProblemIds(source, sql));
    }

    [Fact]
    public void AccessorMemberTakesPrecedenceOverProperty()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Param
            {
                public string? Code { get; set; }

                public string? Name { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                private static string Code => "x";

                [Execute]
                public partial int Update(Param parameter);
            }
            """;
        var sql = ("Accessor.Update", "update T set Name = /*@ Name */'a' where Code = /*@ Code */'x'");

        var text = GeneratorTestHelper.Run(source, sql).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", parameter.Name)", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p1\", Code)", text, StringComparison.Ordinal);
        Assert.Equal(["SDA0514"], GeneratorTestHelper.GetProblemIds(source, sql));
    }

    [Fact]
    public void InjectNameTakesPrecedenceOverProperty()
    {
        const string source = """
            using System;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Param
            {
                public string? Clock { get; set; }

                public string? Name { get; set; }
            }

            [DataAccessor]
            [Inject(typeof(TimeProvider), "Clock")]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(Param parameter);
            }
            """;
        var sql = ("Accessor.Update", "update T set Name = /*@ Name */'a' where Time < /*@ Clock.GetUtcNow() */0");

        var text = GeneratorTestHelper.Run(source, sql).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", parameter.Name)", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p1\", Clock.GetUtcNow())", text, StringComparison.Ordinal);
        Assert.Equal(["SDA0514"], GeneratorTestHelper.GetProblemIds(source, sql));
    }

    [Fact]
    public void ParameterDifferingInCaseDoesNotHideProperty()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Param
            {
                public int Id { get; set; }

                public int Version { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(Param entity, int version);
            }
            """;
        var sql = ("Accessor.Update", "update T set Touched = /*@ version */0 where Id = /*@ Id */0 and Version = /*@ Version */0");

        var text = GeneratorTestHelper.Run(source, sql).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", version)", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p2\", entity.Version)", text, StringComparison.Ordinal);
        Assert.Equal(["SDA0513"], GeneratorTestHelper.GetProblemIds(source, sql));
    }

    [Fact]
    public void TypeOfSameNameDoesNotHideProperty()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal enum Status
            {
                Active,
                Inactive
            }

            internal sealed class Param
            {
                public Status Status { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(Param parameter);
            }
            """;
        var sql = ("Accessor.Update", "update T set Touched = 1 where Status = /*@ Status */0");

        var text = GeneratorTestHelper.Run(source, sql).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", (object?)(int)parameter.Status)", text, StringComparison.Ordinal);
        Assert.Empty(GeneratorTestHelper.GetProblemIds(source, sql));
    }

    [Fact]
    public void TypeOfSameNameKeepsStaticMemberPath()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal static class Limit
            {
                public static int Max => 10;
            }

            internal sealed class Range
            {
                public int Max { get; set; }
            }

            internal sealed class Param
            {
                public Range? Limit { get; set; }

                public string? Name { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(Param parameter);
            }
            """;
        var sql = ("Accessor.Update", "update T set Name = /*@ Name */'a' where Rows < /*@ Limit.Max */0");

        var text = GeneratorTestHelper.Run(source, sql).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", parameter.Name)", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p1\", Limit.Max)", text, StringComparison.Ordinal);
        Assert.Empty(GeneratorTestHelper.GetProblemIds(source, sql));
    }

    [Fact]
    public void KeywordParameterNameIsEscaped()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Param
            {
                public string? Code { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(Param @params);
            }
            """;
        var sql = ("Accessor.Delete", "delete from T where Code = /*@ Code */'x'");

        var text = GeneratorTestHelper.Run(source, sql).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", @params.Code)", text, StringComparison.Ordinal);
        Assert.Empty(GeneratorTestHelper.GetProblemIds(source, sql));
    }
}
