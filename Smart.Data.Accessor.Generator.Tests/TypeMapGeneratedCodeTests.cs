namespace Smart.Data.Accessor.Generator.Tests;

public sealed class TypeMapGeneratedCodeTests
{
    private const string Header = """
        using System.Data;
        using Smart.Data.Accessor.Attributes;

        internal sealed class Entity
        {
            [Key]
            public string Code { get; set; } = string.Empty;

            public string Name { get; set; } = string.Empty;
        }
        """;

    [Fact]
    public void SizeAppliesToParameter()
    {
        var source = Header + """

            [DataAccessor]
            [TypeMap(typeof(string), DbType.AnsiString, Size = 50)]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert(string name);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T (Name) values (/*@ name */'')")).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", name, (global::System.Data.DbType)0, 50);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SizeAppliesToMemberReference()
    {
        var source = Header + """

            [DataAccessor]
            [TypeMap(typeof(string), DbType.AnsiString, Size = 50)]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T (Code, Name) values (/*@ entity.Code */'', /*@ Name */'')")).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", entity.Code, (global::System.Data.DbType)0, 50);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p1\", entity.Name, (global::System.Data.DbType)0, 50);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SizeAppliesToBuilderColumnAndValueParameter()
    {
        var source = Header + """

            [DataAccessor]
            [TypeMap(typeof(string), DbType.AnsiString, Size = 50)]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Insert(Entity entity);

                [Delete(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Delete(string code);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@Code\", entity.Code, (global::System.Data.DbType)0, 50);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@Name\", entity.Name, (global::System.Data.DbType)0, 50);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@code\", code, (global::System.Data.DbType)0, 50);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ProfileSizeAppliesToParameter()
    {
        var source = Header + """

            [AccessorProfile]
            [TypeMap(typeof(string), DbType.AnsiString, Size = 50)]
            internal static class Profile
            {
            }

            [DataAccessor]
            [ExecuteConfig(typeof(Profile))]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert(string name);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T (Name) values (/*@ name */'')")).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", name, (global::System.Data.DbType)0, 50);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ParameterSqlSizeTakesPrecedenceOverSize()
    {
        var source = Header + """

            [DataAccessor]
            [TypeMap(typeof(string), DbType.AnsiString, Size = 50)]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert([SqlSize(10)] string name);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T (Name) values (/*@ name */'')")).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", name, (global::System.Data.DbType)0, 10);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ParameterDbTypeSuppressesTypeMap()
    {
        var source = Header + """

            [DataAccessor]
            [TypeMap(typeof(string), DbType.AnsiString, Size = 50)]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert([DbType(DbType.String)] string name);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T (Name) values (/*@ name */'')")).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", name, (global::System.Data.DbType)16);", text, StringComparison.Ordinal);
    }
}
