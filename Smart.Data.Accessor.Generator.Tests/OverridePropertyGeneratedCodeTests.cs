namespace Smart.Data.Accessor.Generator.Tests;

public sealed class OverridePropertyGeneratedCodeTests
{
    private static string Source(string method) =>
        $$"""
        using System.Collections.Generic;
        using System.Data;
        using System.Data.Common;
        using Smart.Data.Accessor.Attributes;

        internal abstract class BaseEntity
        {
            [Key]
            [Name("ID_")]
            public virtual int Id { get; set; }

            [Ignore]
            public virtual string? Temp { get; set; }

            public virtual int Count { get; set; }

            [AnsiString]
            [SqlSize(10)]
            public virtual string? Code { get; set; }
        }

        internal sealed class Entity : BaseEntity
        {
            public override int Id { get; set; }

            public override string? Temp { get; set; }

            public override int Count { get => base.Count; }

            [DbType(DbType.StringFixedLength)]
            public override string? Code { set => base.Code = value; }
        }

        [DataAccessor]
        internal sealed partial class Accessor
        {
            {{method}}
        }
        """;

    [Fact]
    public void QueryReadsColumnsOfBaseSettings()
    {
        var text = GeneratorTestHelper.Run(Source("[Query] public partial List<Entity> Query(DbConnection con);"), ("Accessor.Query", "select * from T")).AllGeneratedText;

        Assert.Contains("\"ID_\"", text, StringComparison.Ordinal);
        Assert.Contains("if (o.Count >= 0) entity.Count = ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Temp", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuilderUsesBaseSettings()
    {
        var text = GeneratorTestHelper.Run(Source("[Execute] [Update(typeof(Entity))] public partial int Update(DbConnection con, Entity entity);")).AllGeneratedText;

        Assert.Contains("UPDATE \\\"Entity\\\" SET \\\"Count\\\" = @Count, \\\"Code\\\" = @Code WHERE \\\"ID_\\\" = @k_Id", text, StringComparison.Ordinal);
    }

    // The DbType of the overriding property replaces the one of the base, and the size of the base stays
    [Fact]
    public void OwnDbTypeWins()
    {
        var text = GeneratorTestHelper.Run(Source("[Execute] [Insert(typeof(Entity))] public partial int Insert(DbConnection con, Entity entity);")).AllGeneratedText;

        Assert.Contains("\"@Code\", entity.Code, (global::System.Data.DbType)23, 10);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void MemberReferenceUsesBaseSettings()
    {
        var text = GeneratorTestHelper.Run(Source("[Execute] public partial int Update(DbConnection con, Entity entity);"), ("Accessor.Update", "update T set Code = /*@ Code */'' where Id = /*@ entity.Id */0")).AllGeneratedText;

        Assert.Contains("entity.Code, (global::System.Data.DbType)23, 10);", text, StringComparison.Ordinal);
    }
}
