namespace Smart.Data.Accessor.Generator.Tests;

using System.Text.RegularExpressions;

public sealed class SchemaGeneratedCodeTests
{
    private const string StandardOperations = """
        [{0}Insert(typeof(Entity), Table = "Data")]
        [Execute]
        public partial int Insert(Entity entity);

        [{0}Insert(Table = "Data")]
        [Execute]
        public partial int InsertValues(int id, string name);

        [{0}Update(typeof(Entity), Table = "Data")]
        [Execute]
        public partial int Update(Entity entity);

        [{0}Delete(typeof(Entity), Table = "Data")]
        [Execute]
        public partial int Delete(Entity entity);

        [{0}Count(typeof(Entity), Table = "Data")]
        [ExecuteScalar]
        public partial long Count();

        [{0}Truncate(typeof(Entity), Table = "Data")]
        [Execute]
        public partial int Truncate();

        [{0}Select(typeof(Entity), Table = "Data")]
        [Query]
        public partial List<Entity> Select([Limit] int limit, [Offset] int offset);

        [{0}SelectSingle(typeof(Entity), Table = "Data")]
        [QueryFirstOrDefault]
        public partial Entity? SelectSingle(int id);
        """;

    private const string SqlServerOperations = """

        [SqlMerge(typeof(Entity), Table = "Data")]
        [Execute]
        public partial int Merge(Entity entity);
        """;

    private const string MySqlOperations = """

        [MySqlUpsert(typeof(Entity), Table = "Data")]
        [Execute]
        public partial int Upsert(Entity entity);

        [MySqlReplace(typeof(Entity), Table = "Data")]
        [Execute]
        public partial int Replace(Entity entity);

        [MySqlInsertIgnore(typeof(Entity), Table = "Data")]
        [Execute]
        public partial int InsertIgnore(Entity entity);
        """;

    private const string PostgresOperations = """

        [PgUpsert(typeof(Entity), Table = "Data")]
        [Execute]
        public partial int Upsert(Entity entity);
        """;

    [Theory]
    [InlineData("", "", "\"Data\"", "\"dbo\".\"Data\"", 8)]
    [InlineData("Sql", SqlServerOperations, "[Data]", "[dbo].[Data]", 9)]
    [InlineData("MySql", MySqlOperations, "`Data`", "`dbo`.`Data`", 11)]
    [InlineData("Pg", PostgresOperations, "\"Data\"", "\"dbo\".\"Data\"", 9)]
    public void SchemaQualifiesTableInEveryStatement(string prefix, string operations, string table, string qualified, int count)
    {
        var members = StandardOperations.Replace("{0}", prefix, StringComparison.Ordinal) + operations;

        var plain = CommandTexts(members, string.Empty);
        var actual = CommandTexts(members, "[Schema(\"dbo\")]");

        Assert.Equal(count, plain.Count(x => x.Contains(table, StringComparison.Ordinal)));
        Assert.Equal(plain.Select(x => x.Replace(table, qualified, StringComparison.Ordinal)), actual);
        Assert.Equal(plain, CommandTexts(members, "[Schema(\"\")]"));
    }

    [Theory]
    [InlineData("a", "c", "e", "m", "\"m\".\"Entity\"")]
    [InlineData("a", "c", "e", null, "\"e\".\"Entity\"")]
    [InlineData("a", "c", null, null, "\"c\".\"Entity\"")]
    [InlineData("a", null, null, null, "\"a\".\"Entity\"")]
    [InlineData("a", null, "e", null, "\"e\".\"Entity\"")]
    [InlineData(null, "c", null, "m", "\"m\".\"Entity\"")]
    [InlineData("a", "c", "e", "", "\"Entity\"")]
    [InlineData("a", "c", "", null, "\"Entity\"")]
    [InlineData("a", "", null, null, "\"Entity\"")]
    public void SchemaIsResolvedMethodThenEntityThenAccessorThenAssembly(string? assembly, string? accessor, string? entity, string? method, string expected)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            {{(assembly is null ? string.Empty : $"[assembly: Schema(\"{assembly}\")]")}}

            {{Attribute(entity)}}
            internal sealed class Entity
            {
                [Key]
                public int Id { get; set; }
            }

            [DataAccessor]
            {{Attribute(accessor)}}
            internal sealed partial class Accessor
            {
                [Count(typeof(Entity))]
                {{Attribute(method)}}
                [ExecuteScalar]
                public partial long Count();
            }
            """;

        Assert.Equal("SELECT COUNT(*) FROM " + expected, Assert.Single(CommandTexts(source)));

        static string Attribute(string? value) => value is null ? string.Empty : $"[Schema(\"{value}\")]";
    }

    [Fact]
    public void SchemaIsQuotedAsSingleIdentifierWithoutNaming()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class UserAccount
            {
                [Key]
                public int UserId { get; set; }
            }

            [DataAccessor]
            [Naming(NamingConvention.SnakeCaseLower)]
            [Schema("My.Sch\"ema")]
            internal sealed partial class Accessor
            {
                [Count(typeof(UserAccount))]
                [ExecuteScalar]
                public partial long Count();
            }
            """;

        Assert.Equal("SELECT COUNT(*) FROM \"My.Sch\"\"ema\".\"user_account\"", Assert.Single(CommandTexts(source)));
    }

    [Fact]
    public void SchemaIsCombinedWithEntityNameAndTableOnlyMode()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [Name("Users")]
            internal sealed class Entity
            {
                [Key]
                public int Id { get; set; }
            }

            [DataAccessor]
            [Schema("dbo")]
            internal sealed partial class Accessor
            {
                [Count(typeof(Entity))]
                [ExecuteScalar]
                public partial long CountUsers();

                [Count(Table = "Logs")]
                [ExecuteScalar]
                public partial long CountLogs();
            }
            """;

        Assert.Equal(["SELECT COUNT(*) FROM \"dbo\".\"Users\"", "SELECT COUNT(*) FROM \"dbo\".\"Logs\""], CommandTexts(source));
    }

    [Fact]
    public void SchemaDoesNotChangeWrittenSqlOrProcedureName()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            [Schema("dbo")]
            internal sealed partial class Accessor
            {
                [Sql("SELECT COUNT(*) FROM Data")]
                [ExecuteScalar]
                public partial long Count();

                [Procedure("Recalculate")]
                [Execute]
                public partial int Recalculate();
            }
            """;

        Assert.Equal(["SELECT COUNT(*) FROM Data", "Recalculate"], CommandTexts(source));
    }

    private static List<string> CommandTexts(string members, string attribute) =>
        CommandTexts($$"""
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                [Key]
                public int Id { get; set; }

                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            {{attribute}}
            internal sealed partial class Accessor
            {
                {{members}}
            }
            """);

    private static List<string> CommandTexts(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        return Regex.Matches(result.AllGeneratedText, "\\.CommandText = \"(?<sql>(?:[^\"\\\\]|\\\\.)*)\";")
            .Select(static x => x.Groups["sql"].Value.Replace("\\\"", "\"", StringComparison.Ordinal))
            .ToList();
    }
}
