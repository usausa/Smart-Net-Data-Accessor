namespace Smart.Data.Accessor.Generator.Tests;

public sealed class RecordRowGeneratedCodeTests
{
    private static string Source(string type, string declaration = "") =>
        $$"""
        using System.Collections.Generic;
        using System.Data.Common;
        using Smart.Data.Accessor.Attributes;

        {{declaration}}

        [DataAccessor]
        internal sealed partial class Accessor
        {
            [Query]
            public partial List<{{type}}> Query(DbConnection con);
        }
        """;

    [Fact]
    public void PropertiesOutsidePrimaryConstructorAreRead()
    {
        const string declaration = """
            internal sealed record Row(long Id)
            {
                public string? Name { get; set; }
                public int Age { get; init; }
                public int Code { get; private set; }
                [Ignore]
                public int Temp { get; set; }
                [Ignore]
                public required string @class { get; set; }
                public string Text => $"{Id}";
            }
            """;

        var text = GeneratorTestHelper.Run(Source("Row", declaration), ("Accessor.Query", "select * from T")).AllGeneratedText;

        Assert.Contains("var entity = new global::Row(Id: o.Id < 0", text, StringComparison.Ordinal);
        Assert.Contains("if (o.Name >= 0) entity.Name = ", text, StringComparison.Ordinal);
        Assert.Contains("Age = o.Age < 0 ? default(int)! : ", text, StringComparison.Ordinal);
        Assert.Contains("@class = default!,", text, StringComparison.Ordinal);
        Assert.DoesNotContain("o.Code", text, StringComparison.Ordinal);
        Assert.DoesNotContain("o.Temp", text, StringComparison.Ordinal);
        Assert.DoesNotContain("o.Text", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertyOfBaseRecordIsRead()
    {
        const string declaration = """
            internal record BaseRow
            {
                public string? Name { get; set; }
            }

            internal sealed record Row(long Id) : BaseRow;
            """;

        var text = GeneratorTestHelper.Run(Source("Row", declaration), ("Accessor.Query", "select * from T")).AllGeneratedText;

        Assert.Contains("if (o.Name >= 0) entity.Name = ", text, StringComparison.Ordinal);
    }

    // The base constructor has set the property, and a missing column would clear it
    [Fact]
    public void PropertySetByBasePrimaryConstructorIsNotRead()
    {
        const string declaration = """
            internal record BaseRow(long Id);

            internal sealed record Row(long Key) : BaseRow(Key);
            """;

        var text = GeneratorTestHelper.Run(Source("Row", declaration), ("Accessor.Query", "select * from T")).AllGeneratedText;

        Assert.Contains("return new global::Row(Key: ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("o.Id", text, StringComparison.Ordinal);
    }

    [Fact]
    public void RecordOfReferencedAssemblyIsCreatedWithPrimaryConstructor()
    {
        var text = GeneratorTestHelper.RunWithTestAssembly(Source("Smart.Data.Accessor.Generator.Tests.ReferencedPositionalRow"), ("Accessor.Query", "select * from T")).AllGeneratedText;

        Assert.Contains("new global::Smart.Data.Accessor.Generator.Tests.ReferencedPositionalRow(Id: o.Id < 0", text, StringComparison.Ordinal);
        Assert.Contains("\"ID_\"", text, StringComparison.Ordinal);
        Assert.Contains(", Temp: default!)", text, StringComparison.Ordinal);
        Assert.Contains("if (o.Name >= 0) entity.Name = ", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ReferencedSeveralConstructorsRow", "new global::Smart.Data.Accessor.Generator.Tests.ReferencedSeveralConstructorsRow(Id: o.Id < 0")]
    [InlineData("ReferencedNoPositionalRow", "new global::Smart.Data.Accessor.Generator.Tests.ReferencedNoPositionalRow()")]
    [InlineData("ReferencedStructRow", "new global::Smart.Data.Accessor.Generator.Tests.ReferencedStructRow()")]
    public void RecordOfReferencedAssemblyIsCreated(string type, string expected)
    {
        var text = GeneratorTestHelper.RunWithTestAssembly(Source("Smart.Data.Accessor.Generator.Tests." + type), ("Accessor.Query", "select * from T")).AllGeneratedText;

        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("internal interface Row { int Id { get; set; } }")]
    [InlineData("internal abstract class Row { public int Id { get; set; } }")]
    [InlineData("internal abstract record Row(int Id);")]
    [InlineData("internal sealed class Row { private Row() { } public int Id { get; set; } }")]
    [InlineData("internal sealed class Row { public Row(int id) { Id = id; } public int Id { get; set; } }")]
    [InlineData("internal sealed class Row(int id) { public int Id { get; set; } = id; }")]
    public void ElementThatCannotBeCreatedIsReported(string declaration)
    {
        var diagnostics = GeneratorTestHelper.GetProblemIds(Source("Row", declaration), ("Accessor.Query", "select * from T"));

        Assert.Equal(["SDA0315"], diagnostics);
    }

    [Theory]
    [InlineData("internal sealed class Row { public Row(int id = 1) { Id = id; } public int Id { get; set; } }")]
    [InlineData("internal sealed class Row { public Row(params int[] ids) { Id = ids.Length; } public int Id { get; set; } }")]
    [InlineData("internal sealed class Row { internal Row() { } public int Id { get; set; } }")]
    [InlineData("internal struct Row { public int Id { get; set; } }")]
    [InlineData("internal struct Row(int id) { public int Id { get; set; } = id; }")]
    public void ElementWithCallableConstructorIsCreated(string declaration)
    {
        var diagnostics = GeneratorTestHelper.GetProblemIds(Source("Row", declaration), ("Accessor.Query", "select * from T"));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ListOfTypeParameterIsUnsupported()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                public partial List<T> Query<T>(DbConnection con);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Query", "select * from T"));

        Assert.Equal(["SDA0301"], diagnostics);
    }
}
