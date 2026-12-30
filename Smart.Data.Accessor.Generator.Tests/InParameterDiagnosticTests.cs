namespace Smart.Data.Accessor.Generator.Tests;

public sealed class InParameterDiagnosticTests
{
    private static string Source(string parameter) =>
        $$"""
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Data.Common;
        using Smart.Data.Accessor.Attributes;

        internal sealed class Filter
        {
            public string Name { get; set; } = "";

            public List<int> Ids { get; set; } = [];
        }

        internal sealed class IdList : List<int>;

        [DataAccessor]
        internal sealed partial class Accessor
        {
            private readonly int[] fixedIds = [1, 2];

            [Execute]
            public partial int Delete(DbConnection con, {{parameter}});
        }
        """;

    [Theory]
    [InlineData("string ids", "ids")]
    [InlineData("int ids", "ids")]
    [InlineData("int? ids", "@ids")]
    [InlineData("object ids", "ids")]
    [InlineData("IEnumerable ids", "ids")]
    [InlineData("ReadOnlyMemory<int> ids", "ids")]
    [InlineData("Filter filter", "filter")]
    [InlineData("Filter filter", "filter.Name")]
    [InlineData("Filter filter", "Name")]
    public void SingleValueIsReported(string parameter, string name)
    {
        var diagnostics = GeneratorTestHelper.GetProblemIds(Source(parameter), ("Accessor.Delete", $"delete from T where Id in /*@ {name} */(1)"));

        Assert.Equal(["SDA0515"], diagnostics.Where(static x => x != "SDA0510"));
    }

    [Theory]
    [InlineData("int[] ids", "ids")]
    [InlineData("IEnumerable<int>? ids", "ids")]
    [InlineData("List<string> ids", "ids")]
    [InlineData("IdList ids", "ids")]
    [InlineData("byte[] ids", "ids")]
    [InlineData("dynamic ids", "ids")]
    [InlineData("Filter filter", "filter.Ids")]
    [InlineData("Filter filter", "Ids")]
    [InlineData("string text", "text.Split(',')")]
    [InlineData("int id", "fixedIds")]
    public void CollectionIsNotReported(string parameter, string name)
    {
        var diagnostics = GeneratorTestHelper.GetProblemIds(Source(parameter), ("Accessor.Delete", $"delete from T where Id in /*@ {name} */(1)"));

        Assert.DoesNotContain(diagnostics, static x => x != "SDA0510");
    }

    [Fact]
    public void InlineSqlIsReported()
    {
        const string source = """
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                [Sql("delete from T where Id in /*@ ids */(1)")]
                public partial int Delete(DbConnection con, string ids);
            }
            """;

        Assert.Equal(["SDA0515"], GeneratorTestHelper.GetProblemIds(source));
    }
}
