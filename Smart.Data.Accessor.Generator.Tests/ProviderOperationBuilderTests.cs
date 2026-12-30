namespace Smart.Data.Accessor.Generator.Tests;

// C1: per-operation end-to-end coverage of the three non-default providers (SqlServer / MySql / Postgres), confirming each
// dialect's identifier quoting is applied across every standard builder operation — not just Insert/Select (ProviderBuilderTests).
// Doubles as the B1 drift guard: the standard operations share one SQL shape across providers, differing only by quoting.
// C3: the without-entity fallback shapes (SELECT * / UPDATE SET) per provider. All provider attributes are in the flat
// Smart.Data.Accessor.Attributes namespace; the per-row prefix (Sql / MySql / Pg) selects the provider.
public sealed class ProviderOperationBuilderTests
{
    // Escape a raw SQL string the way the generator renders it into a C# string literal, then assert the whole
    // `cmd.CommandText = "...";` line is present. SqlServer brackets / MySql backticks need no escaping; Postgres
    // double quotes become \".
    private static void AssertCommandText(string generatedText, string rawSql)
    {
        var literal = "__cmd.CommandText = \"" + rawSql.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\";";
        Assert.Contains(literal, generatedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "\"{0}\"")]
    [InlineData("Sql", "[{0}]")]
    [InlineData("MySql", "`{0}`")]
    [InlineData("Pg", "\"{0}\"")]
    public void ParameterUsesEntityColumnNameUnlessNamed(string attributePrefix, string quote)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                [Key]
                public int Id { get; set; }

                public int Type { get; set; }

                [Name("USER_NAME")]
                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [{{attributePrefix}}Insert(typeof(Entity), Table = "Data")]
                [Execute]
                public partial int Insert(int id, int type, [Name("user_name")] string name, int other);

                [{{attributePrefix}}Delete(typeof(Entity), Table = "Data")]
                [Execute]
                public partial int Delete(int key, int type, string user_name);

                [{{attributePrefix}}SelectSingle(typeof(Entity), Table = "Data")]
                [QueryFirstOrDefault]
                public partial Entity? Find(int key, int type);
            }
            """;
        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        AssertCommandText(text, $"INSERT INTO {Q("Data")} ({Q("Id")}, {Q("Type")}, {Q("user_name")}, {Q("other")}) VALUES (@id, @type, @name, @other)");
        AssertCommandText(text, $"DELETE FROM {Q("Data")} WHERE {Q("Id")} = @key AND {Q("Type")} = @type AND {Q("USER_NAME")} = @user_name");
        AssertCommandText(text, $"SELECT {Q("Id")}, {Q("Type")}, {Q("USER_NAME")} FROM {Q("Data")} WHERE {Q("Id")} = @key AND {Q("Type")} = @type");

        string Q(string name) => quote.Replace("{0}", name, StringComparison.Ordinal);
    }

    // === C1: standard operations × 3 providers ===

    [Theory]
    [InlineData("Sql", "UPDATE [Data] SET [Name] = @Name, [Age] = @Age WHERE [Id] = @k_Id")]
    [InlineData("MySql", "UPDATE `Data` SET `Name` = @Name, `Age` = @Age WHERE `Id` = @k_Id")]
    [InlineData("Pg", "UPDATE \"Data\" SET \"Name\" = @Name, \"Age\" = @Age WHERE \"Id\" = @k_Id")]
    public void ProviderUpdateQuotesAllIdentifiers(string attributePrefix, string expected)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                [Key]
                public int Id { get; set; }
                public string Name { get; set; } = string.Empty;
                public int Age { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [{{attributePrefix}}Update(typeof(Entity), Table = "Data")]
                [Execute]
                public partial int update(Entity entity);
            }
            """;
        AssertCommandText(GeneratorTestHelper.Run(source).AllGeneratedText, expected);
    }

    [Theory]
    [InlineData("Sql", "DELETE FROM [Data] WHERE [Id] = @id")]
    [InlineData("MySql", "DELETE FROM `Data` WHERE `Id` = @id")]
    [InlineData("Pg", "DELETE FROM \"Data\" WHERE \"Id\" = @id")]
    public void ProviderDeleteQuotesAllIdentifiers(string attributePrefix, string expected)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                [Key]
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [{{attributePrefix}}Delete(typeof(Entity), Table = "Data")]
                [Execute]
                public partial int Del(int id);
            }
            """;
        AssertCommandText(GeneratorTestHelper.Run(source).AllGeneratedText, expected);
    }

    [Theory]
    [InlineData("Sql", "SELECT [Id], [Name] FROM [Data] WHERE [Id] = @id")]
    [InlineData("MySql", "SELECT `Id`, `Name` FROM `Data` WHERE `Id` = @id")]
    [InlineData("Pg", "SELECT \"Id\", \"Name\" FROM \"Data\" WHERE \"Id\" = @id")]
    public void ProviderSelectSingleQuotesAllIdentifiers(string attributePrefix, string expected)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                [Key]
                public int Id { get; set; }
                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [{{attributePrefix}}SelectSingle(typeof(Entity), Table = "Data")]
                [QueryFirstOrDefault]
                public partial Entity? Get(int id);
            }
            """;
        AssertCommandText(GeneratorTestHelper.Run(source).AllGeneratedText, expected);
    }

    [Theory]
    [InlineData("", "DELETE FROM \"Data\" WHERE \"site_id\" = @SiteId AND \"Id\" = @Id")]
    [InlineData("Sql", "DELETE FROM [Data] WHERE [site_id] = @SiteId AND [Id] = @Id")]
    [InlineData("MySql", "DELETE FROM `Data` WHERE `site_id` = @SiteId AND `Id` = @Id")]
    [InlineData("Pg", "DELETE FROM \"Data\" WHERE \"site_id\" = @SiteId AND \"Id\" = @Id")]
    public void DeleteByEntityUsesKeyColumns(string attributePrefix, string expected)
    {
        var text = GeneratorTestHelper.Run(CreateEntityKeySource($"""
            [{attributePrefix}Delete(typeof(Entity), Table = "Data")]
            [Execute]
            public partial int Run(Entity @event);
            """)).AllGeneratedText;

        AssertCommandText(text, expected);
        AssertKeyParameters(text);
    }

    [Theory]
    [InlineData("", "SELECT \"site_id\", \"Name\", \"Id\" FROM \"Data\" WHERE \"site_id\" = @SiteId AND \"Id\" = @Id")]
    [InlineData("Sql", "SELECT [site_id], [Name], [Id] FROM [Data] WHERE [site_id] = @SiteId AND [Id] = @Id")]
    [InlineData("MySql", "SELECT `site_id`, `Name`, `Id` FROM `Data` WHERE `site_id` = @SiteId AND `Id` = @Id")]
    [InlineData("Pg", "SELECT \"site_id\", \"Name\", \"Id\" FROM \"Data\" WHERE \"site_id\" = @SiteId AND \"Id\" = @Id")]
    public void SelectSingleByEntityUsesKeyColumns(string attributePrefix, string expected)
    {
        var text = GeneratorTestHelper.Run(CreateEntityKeySource($"""
            [{attributePrefix}SelectSingle(typeof(Entity), Table = "Data")]
            [QueryFirstOrDefault]
            public partial Entity? Run(Entity @event);
            """)).AllGeneratedText;

        AssertCommandText(text, expected);
        AssertKeyParameters(text);
    }

    [Fact]
    public void DeleteIgnoresPagingParameter()
    {
        var text = GeneratorTestHelper.Run(CreateEntityKeySource("""
            [Delete(typeof(Entity), Table = "Data")]
            [Execute]
            public partial int Run(DateTime siteId, int id, [Limit] int limit);
            """)).AllGeneratedText;

        AssertCommandText(text, "DELETE FROM \"Data\" WHERE \"site_id\" = @siteId AND \"Id\" = @id");
    }

    private static string CreateEntityKeySource(string method) =>
        $$"""
        #nullable enable
        using System;
        using Smart.Data.Accessor.Attributes;
        using Smart.Data.Accessor.Converters;

        internal sealed class TicksConverter : IValueConverter<long, DateTime>
        {
            public static DateTime FromDb(long value) => new(value);
            public static long ToDb(DateTime value) => value.Ticks;
        }

        internal sealed class Entity
        {
            [Key(2)]
            [DatabaseManaged]
            public int Id { get; set; }

            public string Name { get; set; } = string.Empty;

            [Key(1)]
            [Name("site_id")]
            [TypeHandler(typeof(TicksConverter))]
            public DateTime SiteId { get; set; }
        }

        [DataAccessor]
        internal sealed partial class Accessor
        {
            {{method}}
        }
        """;

    private static void AssertKeyParameters(string text)
    {
        Assert.Contains("AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@SiteId\", @event.SiteId", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@Id\", @event.Id", text, StringComparison.Ordinal);
        Assert.DoesNotContain("@Name", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Sql", "SELECT COUNT(*) FROM [Data]")]
    [InlineData("MySql", "SELECT COUNT(*) FROM `Data`")]
    [InlineData("Pg", "SELECT COUNT(*) FROM \"Data\"")]
    public void ProviderCountQuotesTable(string attributePrefix, string expected)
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
                [{{attributePrefix}}Count(typeof(Entity), Table = "Data")]
                [ExecuteScalar]
                public partial long Cnt();
            }
            """;
        AssertCommandText(GeneratorTestHelper.Run(source).AllGeneratedText, expected);
    }

    [Theory]
    [InlineData("Sql", "TRUNCATE TABLE [Data]")]
    [InlineData("MySql", "TRUNCATE TABLE `Data`")]
    [InlineData("Pg", "TRUNCATE TABLE \"Data\"")]
    public void ProviderTruncateQuotesTable(string attributePrefix, string expected)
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
                [{{attributePrefix}}Truncate(typeof(Entity), Table = "Data")]
                [Execute]
                public partial int Clr();
            }
            """;
        AssertCommandText(GeneratorTestHelper.Run(source).AllGeneratedText, expected);
    }

    // === C3: without-entity fallback shapes × 3 providers (these also raise SDA1013; the source is still generated) ===

    [Theory]
    [InlineData("Sql", "SELECT * FROM [Data]")]
    [InlineData("MySql", "SELECT * FROM `Data`")]
    [InlineData("Pg", "SELECT * FROM \"Data\"")]
    public void ProviderSelectWithoutEntityEmitsSelectStar(string attributePrefix, string expected)
    {
        var source = $$"""
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [{{attributePrefix}}Select(Table = "Data")]
                [Query]
                public partial IReadOnlyList<Entity> All();
            }
            """;
        AssertCommandText(GeneratorTestHelper.Run(source).AllGeneratedText, expected);
    }

    [Theory]
    [InlineData("Sql", "UPDATE [Data] SET ")]
    [InlineData("MySql", "UPDATE `Data` SET ")]
    [InlineData("Pg", "UPDATE \"Data\" SET ")]
    public void ProviderUpdateWithoutEntityEmitsSetStub(string attributePrefix, string expected)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [{{attributePrefix}}Update(Table = "Data")]
                [Execute]
                public partial int Touch();
            }
            """;
        AssertCommandText(GeneratorTestHelper.Run(source).AllGeneratedText, expected);
    }
}
