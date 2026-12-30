namespace Smart.Data.Accessor.Generator.Tests;

// Per-kind SQL shape coverage for the default (ANSI) QueryBuilder provider. After the Builder restructure each
// provider owns its own (private) per-kind emit, so the canonical shapes are asserted end-to-end through the ANSI
// generator (double-quote quoting, LIMIT/OFFSET paging) rather than against a shared pure-emit function. Provider
// divergence (bracket / backtick quoting, OFFSET-FETCH paging) is covered by ProviderBuilderTests.
public sealed class AnsiQueryBuilderTests
{
    [Fact]
    public void InsertEmitsPartialClassQueryBuilderAndStatement()
    {
        const string source = """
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
                [Insert(typeof(Entity), Table = "Users")]
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("partial class Accessor", text, StringComparison.Ordinal);
        Assert.Contains("private static void Insert__QueryBuilder(", text, StringComparison.Ordinal);
        // The standard builder double-quotes identifiers; StringLiteral escapes the quotes in the C# literal.
        Assert.Contains("INSERT INTO \\\"Users\\\" (\\\"Id\\\", \\\"Name\\\") VALUES (@Id, @Name)", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@Id\", entity.Id", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@Name\", entity.Name", text, StringComparison.Ordinal);
    }

    // [BindPrefix] のバインドマーカー(既定 '@')は Builder にも適用される。class スコープ ':' は SQL とパラメータ名の両方に効く。
    // [BindPrefix] applies the bind marker (default '@') to the builder too: a class-scope ':' affects both the SQL text and the parameter names.
    [Fact]
    public void BindPrefixChangesBindMarker()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                [Key]
                public int Id { get; set; }

                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            [BindPrefix(':')]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity), Table = "Users")]
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("INSERT INTO \\\"Users\\\" (\\\"Id\\\", \\\"Name\\\") VALUES (:Id, :Name)", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \":Id\", entity.Id", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \":Name\", entity.Name", text, StringComparison.Ordinal);
    }

    // method スコープの [BindPrefix] が class スコープより優先される(コアと同じ解決順 method → class → assembly → '@')。
    // A method-scope [BindPrefix] overrides the class scope (same resolution order as the core: method → class → assembly → '@').
    [Fact]
    public void MethodScopeBindPrefixOverridesClass()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public int Id { get; set; }

                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            [BindPrefix(':')]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity), Table = "Users")]
                [BindPrefix('$')]
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("VALUES ($Id, $Name)", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"$Id\", entity.Id", text, StringComparison.Ordinal);
    }

    [Fact]
    public void CountEmitsCountStatement()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Count(typeof(Entity), Table = "Users")]
                [ExecuteScalar]
                public partial long Count();
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("private static void Count__QueryBuilder(", text, StringComparison.Ordinal);
        Assert.Contains("SELECT COUNT(*) FROM \\\"Users\\\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateEmitsSetAndWhereByKey()
    {
        const string source = """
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
                [Update(typeof(Entity), Table = "Users")]
                [Execute]
                public partial int Update(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("private static void Update__QueryBuilder(", text, StringComparison.Ordinal);
        Assert.Contains("UPDATE \\\"Users\\\" SET \\\"Name\\\" = @Name, \\\"Age\\\" = @Age WHERE \\\"Id\\\" = @k_Id", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@Name\", entity.Name", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@k_Id\", entity.Id", text, StringComparison.Ordinal);
    }

    // 基底クラスのプロパティも列になるため、基底クラスのキーで WHERE を組む。
    // Base class properties are columns too, so the key declared in the base class builds the WHERE clause.
    [Fact]
    public void UpdateUsesKeyDeclaredInBaseClass()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal abstract class EntityBase
            {
                [Key]
                public int Id { get; set; }
            }

            internal sealed class Entity : EntityBase
            {
                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity), Table = "Users")]
                [Execute]
                public partial int Insert(Entity entity);

                [Update(typeof(Entity), Table = "Users")]
                [Execute]
                public partial int Update(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("INSERT INTO \\\"Users\\\" (\\\"Id\\\", \\\"Name\\\") VALUES (@Id, @Name)", text, StringComparison.Ordinal);
        Assert.Contains("UPDATE \\\"Users\\\" SET \\\"Name\\\" = @Name WHERE \\\"Id\\\" = @k_Id", text, StringComparison.Ordinal);
    }

    // 複合キーは宣言順ではなく [Key(order)] の順に値パラメータへ対応付ける。
    // A composite key maps the value parameters in [Key(order)] order, not in declaration order.
    [Fact]
    public void DeleteMapsCompositeKeyInKeyOrder()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class OrderLine
            {
                [Key(2)]
                public int LineNo { get; set; }

                [Key(1)]
                public int OrderId { get; set; }

                public int Quantity { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(typeof(OrderLine), Table = "OrderLines")]
                [Execute]
                public partial int Delete(int orderId, int lineNo);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("DELETE FROM \\\"OrderLines\\\" WHERE \\\"OrderId\\\" = @orderId AND \\\"LineNo\\\" = @lineNo", text, StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateWithoutEntityEmitsSetStub()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Update(Table = "Users")]
                [Execute]
                public partial int Touch();
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("UPDATE \\\"Users\\\" SET ", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SelectSingleEmitsSelectWhereByKey()
    {
        const string source = """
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
                [SelectSingle(typeof(Entity), Table = "Users")]
                [QueryFirstOrDefault]
                public partial Entity? Get(long id);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("private static void Get__QueryBuilder(", text, StringComparison.Ordinal);
        Assert.Contains("SELECT \\\"Id\\\", \\\"Name\\\" FROM \\\"Users\\\" WHERE \\\"Id\\\" = @id", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@id\", id", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TruncateEmitsTruncateTable()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Truncate(typeof(Entity), Table = "Users")]
                [Execute]
                public partial int Clear();
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("private static void Clear__QueryBuilder(", text, StringComparison.Ordinal);
        Assert.Contains("TRUNCATE TABLE \\\"Users\\\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SelectWithLimitOffsetEmitsPaging()
    {
        const string source = """
            using System.Collections.Generic;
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
                [Select(typeof(Entity), Table = "Users")]
                [Query]
                public partial IReadOnlyList<Entity> List([Limit] int limit, [Offset] int offset);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("SELECT \\\"Id\\\", \\\"Name\\\" FROM \\\"Users\\\" LIMIT @limit OFFSET @offset", text, StringComparison.Ordinal);
        // offset → limit の順で束縛される(EmitSelect)。
        // Bound offset-then-limit (EmitSelect).
        var idxOffset = text.IndexOf("AddInParameter(__cmd, \"@offset\"", StringComparison.Ordinal);
        var idxLimit = text.IndexOf("AddInParameter(__cmd, \"@limit\"", StringComparison.Ordinal);
        Assert.True((idxOffset >= 0) && (idxLimit > idxOffset));
    }

    [Fact]
    public void SelectWithoutEntityEmitsSelectStar()
    {
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Select(Table = "Users")]
                [Query]
                public partial IReadOnlyList<Entity> All();
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("SELECT * FROM \\\"Users\\\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void EnumColumnBindsViaUnderlyingCast()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal enum Status
            {
                Active,
                Inactive,
            }

            internal sealed class Entity
            {
                [Key]
                public int Id { get; set; }

                public Status Status { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity), Table = "Users")]
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        // enum は underlying へキャストして束縛。
        // The enum binds via an underlying-type cast.
        Assert.Contains("(object?)(int)entity.Status", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[Limit] int limit", "FROM \\\"Users\\\" LIMIT @limit\"")]
    [InlineData("[Offset] int offset", "FROM \\\"Users\\\" LIMIT 9223372036854775807 OFFSET @offset\"")]
    public void SelectPagingWithSingleParameter(string parameter, string expected)
    {
        var source = $$"""
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public long Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Select(typeof(Entity), Table = "Users")]
                [Query]
                public partial IReadOnlyList<Entity> List({{parameter}});
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    // インターフェースの継承元のキーと列も、クラスの基底と同じく使う。
    // The keys and columns of the interfaces an interface extends are used, as those of a base class.
    [Fact]
    public void BaseInterfaceKeysAndColumnsAreUsed()
    {
        const string source = """
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            internal interface IRow
            {
                [Key]
                int Id { get; set; }
            }

            internal interface IUser : IRow
            {
                [Key]
                int Branch { get; set; }

                string Name { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Insert(typeof(IUser), Table = "Users")]
                [Execute]
                public partial int Insert(DbConnection con, IUser user);

                [Update(typeof(IUser), Table = "Users")]
                [Execute]
                public partial int Update(DbConnection con, IUser user);

                [Delete(typeof(IUser), Table = "Users")]
                [Execute]
                public partial int Delete(DbConnection con, int id, int branch);
            }
            """;

        var text = GeneratorTestHelper.Run(source).AllGeneratedText;

        Assert.Contains("INSERT INTO \\\"Users\\\" (\\\"Id\\\", \\\"Branch\\\", \\\"Name\\\")", text, StringComparison.Ordinal);
        Assert.Contains("WHERE \\\"Id\\\" = @k_Id AND \\\"Branch\\\" = @k_Branch", text, StringComparison.Ordinal);
        Assert.Contains("WHERE \\\"Id\\\" = @id AND \\\"Branch\\\" = @branch", text, StringComparison.Ordinal);
    }
}
