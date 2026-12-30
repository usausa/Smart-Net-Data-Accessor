namespace Smart.Data.Accessor.Generator.Tests;

using System.Globalization;
using System.Reflection;

using Microsoft.CodeAnalysis;

using Smart.Data.Accessor.Generator.Builders;

// Verifies that the source generators report each wired diagnostic for the offending input,
// and that the newly wired SDA0101 does not false-positive on ordinary helper methods.
public partial class DiagnosticTests
{
    // ---- Core generator (SDA) ---------------------------------------------------------------

    [Fact]
    public void Sda0001InvalidClassWhenNotPartialEmitsDiagnostic()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed class Accessor
            {
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA0001");
    }

    [Fact]
    public void Sda0101InvalidMethodWhenDataMethodNotPartialEmitsDiagnostic()
    {
        // SDA0101: a method carrying a data-method attribute must be declared `partial`.
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public int Delete(int id) => 0;
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA0101");
    }

    [Fact]
    public void Sda0101NoInvalidMethodForPlainHelperEmitsNoDiagnostic()
    {
        // Regression guard for the SDA0101 wiring: a plain helper method (no data-method
        // attribute) next to a valid generated method must NOT trigger SDA0101.
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete();

                public int Helper() => 42;
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Delete", "delete from Data"));

        Assert.DoesNotContain(diagnostics, x => x.Id == "SDA0101");
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void Sda0406SqlNotFoundWhenNoSqlAndNoBuilderEmitsDiagnostic()
    {
        // 要素型はマッピング可能にしておく(int だと SDA0307 が先に発火して SQL 解決に到達しない)。
        // Keep the element type mappable (an int element would fire SDA0307 before SQL resolution is reached).
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Row { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                public partial IReadOnlyList<Row> Query();
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA0406");
    }

    [Fact]
    public void Sda0509SqlEmptyWhenSqlFileBlankEmitsDiagnostic()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete();
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Delete", "   "));

        Assert.Contains(diagnostics, x => x.Id == "SDA0509");
    }

    [Fact]
    public void Sda0501SqlCommentNotClosedWhenBlockCommentUnterminatedEmitsDiagnostic()
    {
        // SqlTokenizer throws SqlTokenizerException(CommentNotClosed); BuildSqlEmitCode catches it → SDA0501.
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete();
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Delete", "delete from Data /* oops"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0501");
    }

    [Fact]
    public void Sda0502SqlQuoteNotClosedWhenStringLiteralUnterminatedEmitsDiagnostic()
    {
        // SqlTokenizer throws SqlTokenizerException(QuoteNotClosed); BuildSqlEmitCode catches it → SDA0502.
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete();
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Delete", "delete from Data where Name = 'oops"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0502");
    }

    [Fact]
    public void Sda0003DataAccessorClassNestedEmitsDiagnostic()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed partial class Outer
            {
                [DataAccessor]
                internal sealed partial class Inner
                {
                }
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA0003");
    }

    [Fact]
    public void Sda0004DataAccessorClassGenericEmitsDiagnostic()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor<T>
            {
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA0004");
    }

    [Fact]
    public void Sda0102PartialMethodAlreadyImplementedEmitsDiagnostic()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete();

                public partial int Delete() => 0;
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Delete", "delete from Data"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0102");
    }

    [Fact]
    public void Sda0103MethodNameDuplicatedWithinClassEmitsDiagnostic()
    {
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                [MethodName("Same")]
                public partial IReadOnlyList<int> QueryA();

                [Query]
                [MethodName("Same")]
                public partial IReadOnlyList<int> QueryB();
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Same", "select Value from Data"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0103");
    }

    [Fact]
    public void Sda0007InjectNameDuplicatedEmitsDiagnostic()
    {
        // Class-level [Inject] is only processed once the accessor has at least one data method,
        // so include a valid [Execute] method (backed by a SQL file).
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal interface IServiceA
            {
            }

            internal interface IServiceB
            {
            }

            [DataAccessor]
            [Inject(typeof(IServiceA), "service")]
            [Inject(typeof(IServiceB), "service")]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete();
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Delete", "delete from Data"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0007");
    }

    [Fact]
    public void Sda0302ExecuteReturnInvalidEmitsDiagnostic()
    {
        // [Execute] must return int/void/Task/Task<int>/ValueTask/ValueTask<int>; string is invalid.
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial string Delete();
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Delete", "delete from Data"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0302");
    }

    [Fact]
    public void Sda0307QueryElementHasNoMappableColumnsEmitsDiagnostic()
    {
        // [Query] の要素型にマッピング可能な列(public settable/init プロパティ・record 主 ctor 引数)が無い場合は
        // SDA0307 で弾く(旧来は生成コードが未定義参照 CS0103 で壊れていた)。
        // A [Query] element type with no mappable columns (public settable/init property or record primary-ctor
        // parameter) is rejected with SDA0307 (previously the generated code broke with undefined references, CS0103).
        const string source = """
            using System.Collections.Generic;
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                public partial IReadOnlyList<string> List(DbConnection con);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.List", "select Name from Data"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0307");
    }

    [Fact]
    public void Sda0301QueryScalarPrimitiveReportsUnsupportedReturnInBothSyncAndAsyncEmitsNoDiagnostic()
    {
        // スカラー形(単一プリミティブ)の誤 Query は sync/async とも SDA0301 に揃える([ExecuteScalar] を使うべきケース)。
        // SDA0307 はコレクション要素が非マップ型の場合に限る。
        // A scalar-shaped misuse of Query (single primitive) reports SDA0301 in both sync and async (the user should
        // use [ExecuteScalar]); SDA0307 is reserved for an unmappable collection element.
        const string source = """
            using System.Threading.Tasks;
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                public partial string GetSync(DbConnection con);

                [Query]
                [MethodName("GetAsync")]
                public partial Task<string> GetAsync(DbConnection con);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(
            source,
            ("Accessor.GetSync", "select Name from Data"),
            ("Accessor.GetAsync", "select Name from Data"));

        Assert.Equal(2, diagnostics.Count(x => x.Id == "SDA0301"));
        Assert.DoesNotContain(diagnostics, x => x.Id == "SDA0307");
    }

    [Fact]
    public void Sda0303ExecuteReaderInvalidReturnEmitsDiagnostic()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [ExecuteReader]
                public partial int Read();
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Read", "select * from Data"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0303");
    }

    [Fact]
    public void Sda0404BuilderAndSqlBothPresentEmitsDiagnostic()
    {
        // SDA0404: a QueryBuilder attribute and a SQL file for the same method are ambiguous.
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity))]
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Insert", "insert into Data default values"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0404");
    }

    [Fact]
    public void Sda0105ExecutionKindDuplicatedEmitsDiagnostic()
    {
        // SDA0105: [Execute] and [Query] (both A-group) on the same method are mutually exclusive.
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
                [Execute]
                [Query]
                public partial IReadOnlyList<Entity> Go();
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Go", "select Id from T"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0105");
    }

    [Fact]
    public void Sda0106ProcedureDirectSqlConflictEmitsDiagnostic()
    {
        // SDA0106: [Procedure] and [DirectSql] (both B-group command sources) are mutually exclusive.
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("sp_Foo")]
                [DirectSql]
                [Execute]
                public partial int Go(string sql);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA0106");
    }

    [Fact]
    public void Sda0108SqlAndCommandSourceConflictEmitsDiagnostic()
    {
        // SDA0108: [Sql] は他のコマンドソース([DirectSql] / [Procedure] / QueryBuilder 属性)と併用できない。
        // SDA0108: [Sql] cannot be combined with another command source ([DirectSql] / [Procedure] / QueryBuilder).
        const string source = """
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Sql("select 1")]
                [DirectSql]
                [Execute]
                public partial int WithDirect(DbConnection con, string sql);

                [Sql("select 1")]
                [Procedure("usp")]
                [Execute]
                public partial int WithProcedure(DbConnection con);

                [Sql("select 1")]
                [Insert(typeof(Entity), Table = "Data")]
                [Execute]
                public partial int WithBuilder(DbConnection con, Entity entity);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal(3, diagnostics.Count(x => x.Id == "SDA0108"));
    }

    [Fact]
    public void Sda0104ExecutionKindMissingForCommandSourceAttributesEmitsDiagnostic()
    {
        // SDA0104: 実行種別属性(A 群)は生成マーカーであり必須。B 群(ソース)属性は実行種別を既定しない
        // (旧仕様の [Procedure]/[DirectSql] → Execute 既定は撤回)。
        // SDA0104: the execution-kind attribute (A-group) is the generation marker and mandatory; source
        // attributes never default it (the former [Procedure]/[DirectSql] → Execute default is withdrawn).
        const string source = """
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("usp")]
                public partial int ProcOnly(DbConnection con);

                [DirectSql]
                public partial int DirectOnly(DbConnection con, string sql);

                [Sql("select 1")]
                public partial int InlineOnly(DbConnection con);

                [Insert(typeof(Entity), Table = "Data")]
                public partial int BuilderOnly(DbConnection con, Entity entity);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal(4, diagnostics.Count(x => x.Id == "SDA0104"));
    }

    [Fact]
    public void Sda0111SqlTextEmptyEmitsDiagnostic()
    {
        // SDA0111: [Sql("")] テキストが空 → 警告。
        // SDA0111: [Sql("")] empty SQL text -> warning.
        const string source = """
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                [Sql("")]
                public partial int Touch(DbConnection con);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA0111");
    }

    [Fact]
    public void Sda0402SqlHasSqlFileEmitsDiagnostic()
    {
        // SDA0402: [Sql] は対応する .sql ファイルを持ってはならない(ファイルが黙って無視され食い違う罠を防ぐ)。
        // SDA0402: [Sql] must not have a corresponding .sql file (prevents the file silently diverging unused).
        const string source = """
            using System.Collections.Generic;
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Row { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                [Sql("select Id from Data")]
                public partial IReadOnlyList<Row> List(DbConnection con);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.List", "select Id from Data"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0402");
    }

    [Fact]
    public void Sda0402SqlHasSqlFileWithMethodNameAliasEmitsDiagnostic()
    {
        // SDA0402 のファイル併存チェックは [MethodName] のエイリアスを含むキー({Class}.{Alias}.sql)で判定する。
        // The SDA0402 file-coexistence check keys on the [MethodName] alias ({Class}.{Alias}.sql).
        const string source = """
            using System.Collections.Generic;
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Row { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                [MethodName("ListAlias")]
                [Sql("select Id from Data")]
                public partial IReadOnlyList<Row> List(DbConnection con);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.ListAlias", "select Id from Data"));

        Assert.Contains(diagnostics, x => x.Id == "SDA0402");
    }

    [Fact]
    public void Sda0501InlineSqlParseErrorPointsInsideRawStringLiteralEmitsDiagnostic()
    {
        // SDA0501(コメント未閉塞)の位置が [Sql] の raw string literal 内の該当 "/*" を指す
        // (ファイル方式はメソッド宣言、従来のインラインは属性引数全体しか指せなかった)。
        // SDA0501 (unclosed comment) points at the exact "/*" inside the [Sql] raw string literal
        // (the file form points at the method declaration; inline used to point at the whole argument).
        const string source = """"
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                [Sql("""
                    update Data set Touched = 1
                    where Id = 1 /* broken
                    """)]
                public partial int Touch(DbConnection con);
            }
            """";

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // "/* broken" の "/" は 9 行目(0 基点)・raw literal のインデント 8 + "where Id = 1 "(13 文字) = 21 桁目。
        // The "/" of "/* broken" sits at line 9 (0-based), column 8 (raw indent) + 13 ("where Id = 1 ") = 21.
        var diagnostic = diagnostics.Single(x => x.Id == "SDA0501");
        var position = diagnostic.Location.GetLineSpan().StartLinePosition;
        Assert.Equal(9, position.Line);
        Assert.Equal(21, position.Character);
    }

    [Fact]
    public void Sda0502InlineSqlParseErrorPointsInsideRegularLiteralEmitsDiagnostic()
    {
        // 通常リテラル(エスケープ復号)でも SDA0502(クォート未閉塞)の位置が該当 "'" を指す。
        // A regular literal (escape decoding) also points SDA0502 (unclosed quote) at the exact "'".
        const string source = """
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                [Sql("update Data set Name = 'broken")]
                public partial int Touch(DbConnection con);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // "'broken" の "'" は 7 行目(0 基点)・リテラル内容開始 10 + "update Data set Name = "(23 文字) = 33 桁目。
        // The "'" of "'broken" sits at line 7 (0-based), column 10 (content start) + 23 ("update Data set Name = ") = 33.
        var diagnostic = diagnostics.Single(x => x.Id == "SDA0502");
        var position = diagnostic.Location.GetLineSpan().StartLinePosition;
        Assert.Equal(7, position.Line);
        Assert.Equal(33, position.Character);
    }

    [Fact]
    public void Sda0109ReaderBehaviorInvalidMethodEmitsDiagnostic()
    {
        // SDA0109: [ReaderBehavior] は [ExecuteReader] 専用(Query 形の behavior は F17 で固定)。
        // SDA0109: [ReaderBehavior] is only valid on [ExecuteReader] (Query-shape behaviors are fixed by F17).
        const string source = """
            using System.Collections.Generic;
            using System.Data;
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Row { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                [Sql("select Id from Data")]
                [ReaderBehavior(CommandBehavior.SequentialAccess)]
                public partial IReadOnlyList<Row> List(DbConnection con);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA0109");
    }

    // ---- Builders generator (SDB) -----------------------------------------------------------

    // ------------------------------------------------------------
    // Record mapping
    // ------------------------------------------------------------

    [Fact]
    public void Sda0312RecordPrimaryConstructorPathEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed record Rec(long Id);

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                public partial IReadOnlyList<Rec> Query();
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Query", "select Id from T"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0312");
    }

    [Fact]
    public void Sda0313CollectionReturnEmitsErrorAndThrowingImplementation()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Runtime.CompilerServices;
            using System.Threading;
            using System.Threading.Tasks;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Row { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [QueryFirstOrDefault]
                public partial List<Row> QueryList();

                [QueryFirstOrDefault]
                public partial Task<List<Row>> QueryListAsync();

                [QueryFirstOrDefault]
                public partial IEnumerable<Row> QueryEnumerable();

                [QueryFirstOrDefault]
                public partial IAsyncEnumerable<Row> QueryAsyncEnumerable([EnumeratorCancellation] CancellationToken cancel = default);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(
            source,
            ("Accessor.QueryList", "select Id from T"),
            ("Accessor.QueryListAsync", "select Id from T"),
            ("Accessor.QueryEnumerable", "select Id from T"),
            ("Accessor.QueryAsyncEnumerable", "select Id from T"));

        Assert.Equal(4, result.Count);
        Assert.All(result, static x => Assert.Equal("SDA0313", x));
    }

    [Fact]
    public void Sda0314NonNullableReturnEmitsWarning()
    {
        const string source = """
            using System.Threading.Tasks;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Row { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [QueryFirstOrDefault]
                public partial Row First();

                [QueryFirstOrDefault]
                public partial Task<Row> FirstAsync();
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.First", "select Id from T"), ("Accessor.FirstAsync", "select Id from T"));

        Assert.Equal(2, result.Count);
        Assert.All(result, static x => Assert.Equal("SDA0314", x));
    }

    [Fact]
    public void Sda0314NullableOrObliviousReturnEmitsNoDiagnostic()
    {
        const string source = """
            using System.Threading.Tasks;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Row { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [QueryFirstOrDefault]
                public partial Row? First();

                [QueryFirstOrDefault]
                public partial Task<Row?> FirstAsync();

            #nullable disable
                [QueryFirstOrDefault]
                public partial Row FirstOblivious();
            #nullable restore
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(
            source,
            ("Accessor.First", "select Id from T"),
            ("Accessor.FirstAsync", "select Id from T"),
            ("Accessor.FirstOblivious", "select Id from T"));

        Assert.Empty(result);
    }

    [Fact]
    public void Sda0314ValueTypeReturnEmitsNoDiagnostic()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal struct Row { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [QueryFirstOrDefault]
                public partial Row First();
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.First", "select Id from T"));

        Assert.Empty(result);
    }

    [Fact]
    public void QueryFirstHasNoReturnShapeCheck()
    {
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Row { public long Id { get; set; } }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [QueryFirst]
                public partial Row First();

                [QueryFirst]
                public partial List<Row> QueryList();
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.First", "select Id from T"), ("Accessor.QueryList", "select Id from T"));

        Assert.Empty(result);
    }

    // ------------------------------------------------------------
    // SQL file
    // ------------------------------------------------------------

    [Fact]
    public void Sda0401SqlFileNameCollisionEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = /*@ id */1"), ("Accessor.Execute", "update T set B = /*@ id */1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0401");
    }

    [Fact]
    public void Sda0403DirectSqlHasSqlFileEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [DirectSql]
                [Execute]
                public partial int Execute(string sql);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = 1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0403");
    }

    [Fact]
    public void Sda0405ProcedureHasSqlFileEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("P")]
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = 1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0405");
    }

    // ------------------------------------------------------------
    // SQL parse
    // ------------------------------------------------------------

    [Fact]
    public void Sda0504SqlUnknownPragmaEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = /*!unknown */ /*@ id */1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0504");
    }

    [Fact]
    public void Sda0507UndefinedSqlParameterEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = /*@ id */1 where B = /*@ missing */2"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0507");
    }

    [Fact]
    public void Sda0510UnusedMethodParameterEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(int id, int unused);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = /*@ id */1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0510");
    }

    [Fact]
    public void Sda0510VerbatimParameterNameIsReferenced()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(int @class, string @base);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Update", "update T set Class = /*@ @class */1 where /*# @base */Id = 1"));

        Assert.Empty(result);
    }

    [Fact]
    public void Sda0510ConnectionAndTransactionAreNotReported()
    {
        const string source = """
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int UpdateWithConnection(DbConnection con, int id);

                [Execute]
                public partial int UpdateWithTransaction(DbTransaction tx, int id);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(
            source,
            ("Accessor.UpdateWithConnection", "update T set A = 1 where Id = /*@ id */1"),
            ("Accessor.UpdateWithTransaction", "update T set A = 1 where Id = /*@ id */1"));

        Assert.Empty(result);
    }

    [Fact]
    public void Sda0508SqlPropertyNotFoundEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public long Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(Entity entity);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = /*@ entity.Missing */1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0508");
    }

    // ------------------------------------------------------------
    // Method kind
    // ------------------------------------------------------------

    [Fact]
    public void Sda0205DirectionOnUnsupportedMethodEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            using System.Data;

            internal sealed class Entity
            {
                public long Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                public partial IReadOnlyList<Entity> Query([Direction(ParameterDirection.Output)] out int total);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Query", "select Id from T"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0205");
    }

    [Fact]
    public void Sda0208DirectSqlCommandTextDirectionEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            using System.Data;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [DirectSql]
                [Execute]
                public partial int Execute([Direction(ParameterDirection.Output)] string sql);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = 1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0208");
    }

    [Fact]
    public void Sda0310ExecuteReaderRequiresUsingEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            using System.Data.Common;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [ExecuteReader]
                public partial DbDataReader Read(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Read", "select Id from T where Id = /*@ id */1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0310");
    }

    [Fact]
    public void Sda0308AsyncEnumerableMissingEnumeratorCancellationEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public long Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Query]
                public partial IAsyncEnumerable<Entity> QueryAsync();
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.QueryAsync", "select Id from T"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0308");
    }

    // ------------------------------------------------------------
    // Inject / Provider / Profile
    // ------------------------------------------------------------

    [Fact]
    public void Sda0008InjectNameConflictsWithMemberEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            [Inject(typeof(object), "__dbProvider")]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = 1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0008");
    }

    [Fact]
    public void Sda0013InjectTypeNotResolvableEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            [Inject(typeof(int), "value")]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = 1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0013");
    }

    [Fact]
    public void Sda0014ProviderNameEmptyEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            [Provider("")]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = 1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0014");
    }

    [Fact]
    public void Sda0015ProviderOnPatternAOnlyAccessorEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            using System.Data.Common;

            [DataAccessor]
            [Provider("main")]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(DbConnection con, int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = 1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0015");
    }

    [Fact]
    public void Sda0009ExecuteConfigProfileInvalidEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal static class NotProfile
            {
            }

            [DataAccessor]
            [ExecuteConfig(typeof(NotProfile))]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = 1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0009");
    }

    [Fact]
    public void Sda0010ProfileCircularReferenceEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [AccessorProfile]
            [ExecuteConfig(typeof(Profile))]
            internal static class Profile
            {
            }

            [DataAccessor]
            [ExecuteConfig(typeof(Profile))]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = 1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0010");
    }

    // ------------------------------------------------------------
    // Parameter attributes
    // ------------------------------------------------------------

    [Fact]
    public void Sda0202NameDuplicatedEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute([Name("p")] int a, [Name("p")] int b);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Execute", "update T set A = /*@ p */1"));

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0202");
    }

    [Fact]
    public void Sda0201DirectSqlFirstParamNotStringEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [DirectSql]
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0201");
    }

    [Fact]
    public void Sda0110ProcedureNameEmptyEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("")]
                [Execute]
                public partial int Execute(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0110");
    }

    [Fact]
    public void Sda0204AsyncProcedureRefParamEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            using System.Threading.Tasks;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("P")]
                [Execute]
                public partial Task<int> ExecuteAsync(int id, out int result);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0204");
    }

    [Fact]
    public void Sda0203DbTypeAttributeConflictEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            using System.Data;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("P")]
                [Execute]
                public partial int Execute([DbType(DbType.Int32)][DbType<DbType>(DbType.Int64)] int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0203");
    }

    [Fact]
    public void Sda0209DbTypeProviderEnumNotWhitelistedEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal enum CustomDbType
            {
                Value = 1
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("P")]
                [Execute]
                public partial int Execute([DbType<CustomDbType>(CustomDbType.Value)] int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0209");
    }

    [Fact]
    public void Sda0207DirectionRefKindMismatchEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            using System.Data;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("P")]
                [Execute]
                public partial int Execute([Direction(ParameterDirection.Output)] int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0207");
    }

    [Fact]
    public void Sda1008NoKeyForBuilderEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Delete(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA1008");
    }

    [Fact]
    public void Sda1008CanBeSuppressedAtMethod()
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
            #pragma warning disable SDA1008
                [Delete(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Delete(int id);
            #pragma warning restore SDA1008
            }
            """;

        var problems = GeneratorTestHelper.GetProblemIds(source);

        Assert.Empty(problems);
    }

    // キーの無いエンティティの UPDATE は全行を更新し、Postgres の UPSERT と SQL Server の MERGE は SQL にならないためエラー。
    // MySQL の UPSERT はキーが無くても成り立つので SDA1008 の警告のまま。
    // An UPDATE of an entity without a key updates every row, and the Postgres UPSERT / SQL Server MERGE are not valid SQL, so
    // they are errors. The MySQL UPSERT works without a key, so it stays the SDA1008 warning.
    [Theory]
    [InlineData("Update", "SDA1006")]
    [InlineData("SqlUpdate", "SDA1006")]
    [InlineData("PgUpdate", "SDA1006")]
    [InlineData("MySqlUpdate", "SDA1006")]
    [InlineData("PgUpsert", "SDA1006")]
    [InlineData("SqlMerge", "SDA1006")]
    [InlineData("MySqlUpsert", "SDA1008")]
    public void KeyedStatementWithoutKeyEmitsDiagnostic(string attribute, string id)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public int Id { get; set; }

                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [{{attribute}}(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Save(Entity entity);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal([id], diagnostics.Select(static x => x.Id));
    }

    [Theory]
    [InlineData("Select", "int type", "type")]
    [InlineData("Count", "int type", "type")]
    [InlineData("Truncate", "int id", "id")]
    [InlineData("Insert", "Entity entity, int extra", "extra")]
    [InlineData("Update", "Entity entity, int extra", "extra")]
    [InlineData("Delete", "int id, [Limit] int limit", "limit")]
    [InlineData("SelectSingle", "int id, [Offset] int offset", "offset")]
    [InlineData("SqlSelect", "int type", "type")]
    [InlineData("SqlCount", "int type", "type")]
    [InlineData("SqlTruncate", "int id", "id")]
    [InlineData("SqlInsert", "Entity entity, int extra", "extra")]
    [InlineData("SqlUpdate", "Entity entity, int extra", "extra")]
    [InlineData("SqlDelete", "int id, [Limit] int limit", "limit")]
    [InlineData("SqlSelectSingle", "int id, [Offset] int offset", "offset")]
    [InlineData("MySqlSelect", "int type", "type")]
    [InlineData("MySqlCount", "int type", "type")]
    [InlineData("MySqlTruncate", "int id", "id")]
    [InlineData("MySqlInsert", "Entity entity, int extra", "extra")]
    [InlineData("MySqlUpdate", "Entity entity, int extra", "extra")]
    [InlineData("MySqlDelete", "int id, [Limit] int limit", "limit")]
    [InlineData("MySqlSelectSingle", "int id, [Offset] int offset", "offset")]
    [InlineData("PgSelect", "int type", "type")]
    [InlineData("PgCount", "int type", "type")]
    [InlineData("PgTruncate", "int id", "id")]
    [InlineData("PgInsert", "Entity entity, int extra", "extra")]
    [InlineData("PgUpdate", "Entity entity, int extra", "extra")]
    [InlineData("PgDelete", "int id, [Limit] int limit", "limit")]
    [InlineData("PgSelectSingle", "int id, [Offset] int offset", "offset")]
    [InlineData("Delete", "Entity entity, int extra", "extra")]
    [InlineData("SelectSingle", "Entity entity, int extra", "extra")]
    [InlineData("Insert", "int id, [Limit] int limit", "limit")]
    [InlineData("Select", "[Limit] int limit, [Limit] int second", "second")]
    [InlineData("SqlMerge", "Entity entity, int extra", "extra")]
    [InlineData("PgUpsert", "Entity entity, int extra", "extra")]
    [InlineData("MySqlUpsert", "Entity entity, int extra", "extra")]
    [InlineData("MySqlReplace", "Entity entity, int extra", "extra")]
    [InlineData("MySqlInsertIgnore", "Entity entity, int extra", "extra")]
    public void UnusedBuilderParameterEmitsSda1015(string attribute, string parameters, string unused)
    {
        var diagnostics = GeneratorTestHelper.GetDiagnostics(CreateBuilderParameterSource(attribute, parameters));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("SDA1015", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains($"parameter=[{unused}]", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Select", "DbConnection con, [Limit] int limit, [Offset] int offset, CancellationToken token")]
    [InlineData("Count", "DbConnection con, DbTransaction tx")]
    [InlineData("Insert", "Entity entity")]
    [InlineData("Insert", "int id, string name")]
    [InlineData("Update", "Entity entity")]
    [InlineData("Delete", "int id, string name")]
    [InlineData("SelectSingle", "int id, string name")]
    [InlineData("SqlSelect", "DbConnection con, [Limit] int limit, [Offset] int offset, CancellationToken token")]
    [InlineData("SqlCount", "DbConnection con, DbTransaction tx")]
    [InlineData("SqlInsert", "Entity entity")]
    [InlineData("SqlInsert", "int id, string name")]
    [InlineData("SqlUpdate", "Entity entity")]
    [InlineData("SqlDelete", "int id, string name")]
    [InlineData("SqlSelectSingle", "int id, string name")]
    [InlineData("MySqlSelect", "DbConnection con, [Limit] int limit, [Offset] int offset, CancellationToken token")]
    [InlineData("MySqlCount", "DbConnection con, DbTransaction tx")]
    [InlineData("MySqlInsert", "Entity entity")]
    [InlineData("MySqlInsert", "int id, string name")]
    [InlineData("MySqlUpdate", "Entity entity")]
    [InlineData("MySqlDelete", "int id, string name")]
    [InlineData("MySqlSelectSingle", "int id, string name")]
    [InlineData("PgSelect", "DbConnection con, [Limit] int limit, [Offset] int offset, CancellationToken token")]
    [InlineData("PgCount", "DbConnection con, DbTransaction tx")]
    [InlineData("PgInsert", "Entity entity")]
    [InlineData("PgInsert", "int id, string name")]
    [InlineData("PgUpdate", "Entity entity")]
    [InlineData("PgDelete", "int id, string name")]
    [InlineData("PgSelectSingle", "int id, string name")]
    [InlineData("Delete", "Entity entity")]
    [InlineData("SelectSingle", "Entity entity")]
    [InlineData("SqlDelete", "Entity entity")]
    [InlineData("SqlSelectSingle", "Entity entity")]
    [InlineData("MySqlDelete", "Entity entity")]
    [InlineData("MySqlSelectSingle", "Entity entity")]
    [InlineData("PgDelete", "Entity entity")]
    [InlineData("PgSelectSingle", "Entity entity")]
    [InlineData("SqlMerge", "Entity entity")]
    [InlineData("PgUpsert", "Entity entity")]
    [InlineData("MySqlUpsert", "Entity entity")]
    public void UsedBuilderParameterEmitsNoDiagnostic(string attribute, string parameters)
    {
        var problems = GeneratorTestHelper.GetProblemIds(CreateBuilderParameterSource(attribute, parameters));

        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("Delete")]
    [InlineData("SelectSingle")]
    [InlineData("SqlDelete")]
    [InlineData("SqlSelectSingle")]
    [InlineData("MySqlDelete")]
    [InlineData("MySqlSelectSingle")]
    [InlineData("PgDelete")]
    [InlineData("PgSelectSingle")]
    public void EntityParameterWithoutKeyEmitsSda1006(string attribute)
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
                [{{attribute}}(typeof(Entity))]
                [Execute]
                public partial int Run(Entity entity);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal(["SDA1006"], diagnostics.Select(static x => x.Id));
    }

    [Theory]
    [InlineData("Delete", "Execute", "int", "Id", "SDA1011")]
    [InlineData("Delete", "Execute", "int", "Value")]
    [InlineData("SelectSingle", "QueryFirstOrDefault", "Entity?", "Id", "SDA0304")]
    [InlineData("SelectSingle", "ExecuteScalar", "int", "Id", "SDA1011")]
    [InlineData("SelectSingle", "ExecuteScalar", "int", "Value")]
    public void EntityParameterReportsOnlyKeyConverterProblem(string attribute, string methodType, string returnType, string property, params string[] ids)
    {
        var source = $$"""
            #nullable enable
            using Smart.Data.Accessor.Attributes;

            internal sealed class NotAConverter
            {
            }

            internal sealed class Entity
            {
                [Key]
                {{(property == "Id" ? "[TypeHandler(typeof(NotAConverter))]" : string.Empty)}}
                public long Id { get; set; }

                {{(property == "Value" ? "[TypeHandler(typeof(NotAConverter))]" : string.Empty)}}
                public long Value { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [{{attribute}}(typeof(Entity))]
                [{{methodType}}]
                public partial {{returnType}} Run(Entity entity);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal(ids, diagnostics.Select(static x => x.Id));
    }

    [Theory]
    [InlineData("Select(Table = \"T\")", "int type")]
    [InlineData("Update(Table = \"T\")", "int id")]
    public void UnresolvableBuilderEmitsOnlySda1005(string attribute, string parameters)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [{{attribute}}]
                [Execute]
                public partial int Run({{parameters}});
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal(["SDA1005"], diagnostics.Select(static x => x.Id));
    }

    private static string CreateBuilderParameterSource(string attribute, string parameters) =>
        $$"""
        using System.Data.Common;
        using System.Threading;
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
            [{{attribute}}(typeof(Entity))]
            [Execute]
            public partial int Run({{parameters}});
        }
        """;

    [Fact]
    public void ErrorsCannotBeSuppressed()
    {
        var descriptors = new[]
            {
                typeof(DataAccessorGenerator).Assembly.GetType("Smart.Data.Accessor.Generator.Diagnostics", throwOnError: true)!,
                typeof(QueryBuilderGenerator).Assembly.GetType("Smart.Data.Accessor.Shared.Builders.BuilderDiagnostics", throwOnError: true)!
            }
            .SelectMany(static x => x.GetProperties(BindingFlags.Public | BindingFlags.Static))
            .Where(static x => x.PropertyType == typeof(DiagnosticDescriptor))
            .Select(static x => (DiagnosticDescriptor)x.GetValue(null)!)
            .ToList();

        Assert.All(
            descriptors.Where(static x => x.DefaultSeverity == DiagnosticSeverity.Error),
            static x => Assert.Equal([WellKnownDiagnosticTags.NotConfigurable, WellKnownDiagnosticTags.Compiler], x.CustomTags));
        Assert.All(
            descriptors.Where(static x => x.DefaultSeverity != DiagnosticSeverity.Error),
            static x => Assert.Empty(x.CustomTags));
    }

    [Fact]
    public void Sda1007TypeMapTypeHandlerConflictEmitsDiagnostic()
    {
        // Arrange
        const string source = """
            using System;
            using Smart.Data.Accessor.Attributes;
            using Smart.Data.Accessor.Converters;

            internal sealed class Conv : IValueConverter<long, DateTime>
            {
                public static DateTime FromDb(long value) => new(value);

                public static long ToDb(DateTime value) => value.Ticks;
            }

            internal sealed class Entity
            {
                [Key]
                public long Id { get; set; }

                [TypeHandler(typeof(Conv))]
                public DateTime CreatedAt { get; set; }
            }

            [DataAccessor]
            [TypeMap(typeof(DateTime), System.Data.DbType.Int64)]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA1007");
    }

    [Theory]
    [InlineData("[DbType(DbType.String)][DbType<DbType>(DbType.String)] public string Value { get; set; } = string.Empty;", "SDA1009")]
    [InlineData("[DbType<CustomDbType>(CustomDbType.Value)] public string Value { get; set; } = string.Empty;", "SDA1010")]
    [InlineData("[TypeHandler(typeof(NotAConverter))] public long Value { get; set; }", "SDA1011")]
    [InlineData("[TypeHandler(typeof(TicksConverter))] public string Value { get; set; } = string.Empty;", "SDA1012")]
    [InlineData("[TypeHandler(typeof(ExplicitConverter))] public DateTime Value { get; set; }", "SDA1013")]
    [InlineData("[TypeHandler(typeof(TicksConverter))][TypeHandler(typeof(TicksConverter))] public DateTime Value { get; set; }", "SDA1014")]
    public void BuilderColumnBindingProblemEmitsDiagnostic(string property, string id)
    {
        var source = $$"""
            using System;
            using System.Data;
            using Smart.Data.Accessor.Attributes;
            using Smart.Data.Accessor.Converters;

            internal enum CustomDbType
            {
                Value = 1
            }

            internal sealed class NotAConverter
            {
            }

            internal sealed class TicksConverter : IValueConverter<long, DateTime>
            {
                public static DateTime FromDb(long value) => new(value);
                public static long ToDb(DateTime value) => value.Ticks;
            }

            internal sealed class ExplicitConverter : IValueConverter<long, DateTime>
            {
                static DateTime IValueConverter<long, DateTime>.FromDb(long value) => new(value);
                static long IValueConverter<long, DateTime>.ToDb(DateTime value) => value.Ticks;
            }

            internal sealed class Entity
            {
                [Key]
                public long Id { get; set; }

                {{property}}
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Insert(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal([id], diagnostics.Select(static x => x.Id));
    }

    [Fact]
    public void BuilderSelectDoesNotRepeatReaderConverterDiagnostic()
    {
        const string source = """
            using System.Collections.Generic;
            using Smart.Data.Accessor.Attributes;

            internal sealed class NotAConverter
            {
            }

            internal sealed class Entity
            {
                [Key]
                public long Id { get; set; }

                [TypeHandler(typeof(NotAConverter))]
                public long Value { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Select(typeof(Entity), Table = "T")]
                [Query]
                public partial List<Entity> List();
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal(["SDA0304"], diagnostics.Select(static x => x.Id));
    }

    [Theory]
    [InlineData("[QueryFirstOrDefault] public partial Entity? Get(long id);")]
    [InlineData("[QueryFirstOrDefault] public partial Task<Entity?> GetAsync(long id);")]
    [InlineData("[QueryFirstOrDefault] public partial ValueTask<Entity?> GetAsync(long id);")]
    [InlineData("[Query] public partial List<Entity> List(long id);")]
    [InlineData("[Query] public partial IAsyncEnumerable<Entity> List(long id, [EnumeratorCancellation] CancellationToken cancel = default);")]
    public void BuilderKeyParameterDoesNotRepeatReaderConverterDiagnostic(string method)
    {
        var source = $$"""
            using System.Collections.Generic;
            using System.Runtime.CompilerServices;
            using System.Threading;
            using System.Threading.Tasks;
            using Smart.Data.Accessor.Attributes;

            internal sealed class NotAConverter
            {
            }

            internal sealed class Entity
            {
                [Key]
                [TypeHandler(typeof(NotAConverter))]
                public long Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [SelectSingle(typeof(Entity), Table = "T")]
                {{method}}
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal(["SDA0304"], diagnostics.Select(static x => x.Id));
    }

    [Theory]
    [InlineData("[TypeHandler(typeof(NotAConverter))] public long Value { get; set; }", "long", "SDA1011")]
    [InlineData("[TypeHandler(typeof(TicksConverter))] public string Value { get; set; } = string.Empty;", "string", "SDA1012")]
    [InlineData("[TypeHandler(typeof(ExplicitConverter))] public DateTime Value { get; set; }", "DateTime", "SDA1013")]
    [InlineData("[TypeHandler(typeof(TicksConverter))][TypeHandler(typeof(TicksConverter))] public DateTime Value { get; set; }", "DateTime", "SDA1014")]
    public void BuilderKeyParameterBorrowingBrokenConverterEmitsDiagnostic(string property, string type, string id)
    {
        var source = $$"""
            using System;
            using Smart.Data.Accessor.Attributes;
            using Smart.Data.Accessor.Converters;

            internal sealed class NotAConverter
            {
            }

            internal sealed class TicksConverter : IValueConverter<long, DateTime>
            {
                public static DateTime FromDb(long value) => new(value);
                public static long ToDb(DateTime value) => value.Ticks;
            }

            internal sealed class ExplicitConverter : IValueConverter<long, DateTime>
            {
                static DateTime IValueConverter<long, DateTime>.FromDb(long value) => new(value);
                static long IValueConverter<long, DateTime>.ToDb(DateTime value) => value.Ticks;
            }

            internal sealed class Entity
            {
                [Key]
                {{property}}
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Delete({{type}} value);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal([id], diagnostics.Select(static x => x.Id));
    }

    [Theory]
    [InlineData("[Delete(typeof(Entity), Table = \"T\")][Execute] public partial int Delete(long id, long value);")]
    [InlineData("[Insert(typeof(Entity), Table = \"T\")][Execute] public partial int Insert(long id, long value);")]
    [InlineData("[MySqlReplace(typeof(Entity), Table = \"T\")][Execute] public partial int Replace(long id, long value);")]
    [InlineData("[MySqlInsertIgnore(typeof(Entity), Table = \"T\")][Execute] public partial int InsertIgnore(long id, long value);")]
    [InlineData("[SelectSingle(typeof(Entity), Table = \"T\")][QueryFirstOrDefault] public partial Summary? Get(long id, long value);")]
    public void BuilderNamedParameterBorrowingBrokenConverterEmitsDiagnostic(string method)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            internal sealed class NotAConverter
            {
            }

            internal sealed class Entity
            {
                [Key]
                public long Id { get; set; }

                [TypeHandler(typeof(NotAConverter))]
                public long Value { get; set; }
            }

            internal sealed class Summary
            {
                public long Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                {{method}}
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal(["SDA1011"], diagnostics.Select(static x => x.Id));
    }

    [Theory]
    [InlineData("internal sealed class Entity { [Key][TypeHandler(typeof(NotAConverter))] public long Id { get; } public long Value { get; set; } }", "Get(long id)", "SDA1011")]
    [InlineData("internal sealed class Entity { [Key][TypeHandler(typeof(NotAConverter))] public long Id { get; private set; } public long Value { get; set; } }", "Get(long id)", "SDA1011")]
    [InlineData("internal sealed class Entity { [Key][TypeHandler(typeof(NotAConverter))] public long Id { get; init; } public long Value { get; set; } }", "Get(long id)", "SDA0304")]
    [InlineData("internal sealed record Entity([property: Key][property: TypeHandler(typeof(NotAConverter))] long Id);", "Get(long id)", "SDA0304,SDA0312")]
    [InlineData("internal sealed record Entity([property: Key] long Id) { [TypeHandler(typeof(NotAConverter))] public long Value { get; set; } }", "Get(long id, long value)", "SDA0304,SDA0312")]
    public void BuilderSelectSingleReportsBorrowedConverterOnce(string entity, string method, string ids)
    {
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            internal sealed class NotAConverter
            {
            }

            {{entity}}

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [SelectSingle(typeof(Entity), Table = "T")]
                [QueryFirstOrDefault]
                public partial Entity? {{method}};
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal(ids.Split(','), diagnostics.Select(static x => x.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void BuilderKeyParameterDoesNotRepeatColumnDbTypeDiagnostic()
    {
        const string source = """
            using System;
            using System.Data;
            using Smart.Data.Accessor.Attributes;
            using Smart.Data.Accessor.Converters;

            internal sealed class TicksConverter : IValueConverter<long, DateTime>
            {
                public static DateTime FromDb(long value) => new(value);
                public static long ToDb(DateTime value) => value.Ticks;
            }

            internal sealed class Entity
            {
                [Key]
                [DbType(DbType.Int64)]
                [DbType<DbType>(DbType.Int64)]
                [TypeHandler(typeof(TicksConverter))]
                public DateTime Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(typeof(Entity), Table = "T")]
                [Execute]
                public partial int Delete(DateTime id);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal(["SDA1009"], diagnostics.Select(static x => x.Id));
    }

    [Theory]
    [InlineData("[TypeHandler(typeof(NotAConverter))]", "", "[TypeHandler(typeof(NotAConverter))] long id", "SDA0304")]
    [InlineData("", "[TypeHandler(typeof(ExplicitConverter))]", "long id", "SDA0306")]
    public void BuilderKeyParameterDoesNotRepeatParameterConverterDiagnostic(string property, string scope, string parameter, string id)
    {
        var source = $$"""
            using System;
            using Smart.Data.Accessor.Attributes;
            using Smart.Data.Accessor.Converters;

            internal sealed class NotAConverter
            {
            }

            internal sealed class ExplicitConverter : IValueConverter<DateTime, long>
            {
                static long IValueConverter<DateTime, long>.FromDb(DateTime value) => value.Ticks;
                static DateTime IValueConverter<DateTime, long>.ToDb(long value) => new(value);
            }

            internal sealed class Entity
            {
                [Key]
                {{property}}
                public long Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Delete(typeof(Entity), Table = "T")]
                [Execute]
                {{scope}}
                public partial int Delete({{parameter}});
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Equal([id], diagnostics.Select(static x => x.Id));
    }

    [Fact]
    public void Sda1001BuilderInvalidContainerWhenNotPartialEmitsDiagnostic()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            internal sealed class Entity
            {
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed class NotPartial
            {
                [Insert(typeof(Entity))]
                public int Insert(Entity entity) => 0;
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA1001");
    }

    [Fact]
    public void Sda1003BuilderMissingTableEmitsDiagnostic()
    {
        // SDA1003: [Insert] with neither an entity type nor a Table name.
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Insert]
                public int Insert(int id) => 0;
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA1003");
    }

    [Fact]
    public void Sda1005BuilderSelectColumnsUnresolvableEmitsDiagnostic()
    {
        // SDA1005: [Select] with only a Table name cannot determine the column list.
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Select(Table = "Data")]
                public int Query() => 0;
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA1005");
    }

    [Fact]
    public void Sda1002BuilderQueryBuilderDuplicatedEmitsDiagnostic()
    {
        // SDA1002: more than one QueryBuilder attribute on a single method.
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
                [Insert(typeof(Entity))]
                [Update(typeof(Entity))]
                public int Modify(Entity entity) => 0;
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, x => x.Id == "SDA1002");
    }

    [Fact]
    public void Sda0005NamingValueUndefinedEmitsDiagnostic()
    {
        // SDA0005: [Naming] cast to an enum value outside NamingConvention (treated as None).
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            [Naming((NamingConvention)99)]
            internal sealed partial class Accessor
            {
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        Assert.Contains(diagnostics, static x => x.Id == "SDA0005");
    }

    [Fact]
    public void Sda0206ReturnValueDirectionOnArgumentEmitsDiagnostic()
    {
        const string source = """
            using System.Data;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Procedure("usp_Foo")]
                [Execute]
                public partial void Foo([Direction(ParameterDirection.ReturnValue)] out int rc);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // [Direction(ReturnValue)] is retired everywhere.
        Assert.Contains(diagnostics, x => x.Id == "SDA0206");
    }

    [Theory]
    [InlineData("internal static partial class Accessor")]
    [InlineData("internal abstract partial class Accessor")]
    [InlineData("internal sealed partial record Accessor")]
    [InlineData("file sealed partial class Accessor")]
    public void Sda0002UnsupportedClassKindEmitsDiagnostic(string declaration)
    {
        // Arrange
        var source = $$"""
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            {{declaration}}
            {
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source);

        // Assert
        Assert.Contains(diagnostics, static x => x.Id == "SDA0002");
    }

    [Fact]
    public void Sda0011ClassNamesDifferingOnlyInCaseGenerateTheFirstOnly()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            namespace Demo;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(int id);
            }

            [DataAccessor]
            internal sealed partial class accessor
            {
                [Execute]
                public partial int Delete(int id);
            }
            """;

        // Act
        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where Id = /*@ id */0"), ("accessor.Delete", "delete from Data where Id = /*@ id */0"));

        // Assert
        Assert.Contains("SDA0011", result);
        Assert.DoesNotContain("CS8785", result);
    }

    [Fact]
    public void AttributeOnTwoPartialDeclarationsGeneratesOnce()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(int id);
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
            }
            """;

        // Act
        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where Id = /*@ id */0"));

        // Assert
        Assert.Equal(["CS0579"], result);
    }

    [Fact]
    public void Sda0012InvalidSkipLocalsInitValueEmitsWarning()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(int id);
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnosticsWithProperty("SmartDataAccessor_SkipLocalsInit", "yes", source, ("Accessor.Delete", "delete from Data where Id = /*@ id */0"));

        // Assert
        var diagnostic = Assert.Single(diagnostics, static x => x.Id == "SDA0012");
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
    }

    [Theory]
    [InlineData("", "[DbType((DbType)999)] int id", "")]
    [InlineData("", "[Direction((ParameterDirection)99)] int id", "")]
    [InlineData("[ReaderBehavior((CommandBehavior)1024)]", "int id", "")]
    [InlineData("", "int id", "[TypeMap(typeof(int), (DbType)999)]")]
    public void Sda0006UndefinedEnumValueEmitsError(string methodAttribute, string parameter, string classAttribute)
    {
        // Arrange
        var method = methodAttribute.Length > 0
            ? $"[ExecuteReader]\n    {methodAttribute}\n    public partial DbDataReader Select({parameter});"
            : $"[Execute]\n    public partial int Select({parameter});";
        var source = $$"""
            using System.Data;
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            {{classAttribute}}
            internal sealed partial class Accessor
            {
                {{method}}
            }
            """;

        // Act
        var diagnostics = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Select", "select * from Data where Id = /*@ id */0"));

        // Assert
        var diagnostic = Assert.Single(diagnostics, static x => x.Id == "SDA0006");
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [Fact]
    public void Sda0507UnknownNameEmitsErrorAndThrowingImplementation()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(int id);
            }
            """;

        // Act
        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where Id = /*@ id */0 and Type = /*@ missing */0"));

        // Assert
        Assert.Contains("SDA0507", result);
        Assert.DoesNotContain("CS0103", result);
        Assert.DoesNotContain("CS8795", result);
    }

    [Fact]
    public void Sda0507ClassMembersAndInjectNamesResolve()
    {
        // Arrange
        const string source = """
            using System;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            [Inject(typeof(TimeProvider), "clock")]
            internal sealed partial class Accessor
            {
                private const int Limit = 10;

                private static int Type => 1;

                [Execute]
                public partial int Delete(int id);
            }
            """;

        // Act
        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where Id = /*@ id */0 and Type = /*@ Type */0 and Rows < /*@ Limit */0 and Time < /*@ clock.GetUtcNow() */0"));

        // Assert
        Assert.DoesNotContain("SDA0507", result);
        Assert.DoesNotContain(result, static x => x.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sda0508InternalInterfaceAndExtensionMembersResolve()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public interface INamed
            {
                string Name { get; }
            }

            public interface IEntity : INamed
            {
            }

            public sealed class Filter
            {
                internal int Type { get; set; }
            }

            public static class FilterExtensions
            {
                public static int Limit(this Filter filter) => filter.Type * 10;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(Filter filter, IEntity entity);
            }
            """;

        // Act
        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where Type = /*@ filter.Type */0 and Rows < /*@ filter.Limit() */0 and Name = /*@ entity.Name */'a'"));

        // Assert
        Assert.DoesNotContain("SDA0508", result);
        Assert.DoesNotContain(result, static x => x.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sda0508ExtensionPropertyResolves()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Filter
            {
                public int Type { get; set; }
            }

            public static class FilterExtensions
            {
                extension(Filter filter)
                {
                    public int Limit => filter.Type * 10;
                }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(Filter filter);
            }
            """;

        // Act
        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where Rows < /*@ filter.Limit */0"));

        // Assert
        Assert.DoesNotContain("SDA0508", result);
        Assert.DoesNotContain(result, static x => x.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sda0508UnknownMemberEmitsErrorAndThrowingImplementation()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Filter
            {
                public int Type { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(Filter filter);
            }
            """;

        // Act
        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where Type = /*@ filter.Kind */0"));

        // Assert
        Assert.Contains("SDA0508", result);
        Assert.DoesNotContain("CS1061", result);
        Assert.DoesNotContain("CS8795", result);
    }

    [Fact]
    public void Sda0507CallIsNotBoundToProperty()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public int Code { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(Param parameter);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where Code = /*@ Code() */0"));

        Assert.Contains("SDA0507", result);
        Assert.DoesNotContain(result, static x => x.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sda0511PropertyOfTwoParametersEmitsErrorAndThrowingImplementation()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public int Code { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(Param first, Param second);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where Code = /*@ Code */0 and A = /*@ first.Code */0 and B = /*@ second.Code */0"));

        Assert.Contains("SDA0511", result);
        Assert.DoesNotContain("SDA0507", result);
        Assert.DoesNotContain(result, static x => x.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sda0511InlineSqlPropertyOfTwoParametersEmitsErrorAndThrowingImplementation()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public int Code { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                [Sql("delete from Data where Code = /*@ Code */0 and A = /*@ first.Code */0 and B = /*@ second.Code */0")]
                public partial int Delete(Param first, Param second);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source);

        Assert.Contains("SDA0511", result);
        Assert.DoesNotContain("SDA0507", result);
        Assert.DoesNotContain(result, static x => x.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sda0511PragmaMemberResolvesPropertyOfTwoParameters()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            namespace App
            {
                public static class Consts
                {
                    public static int Code => 1;
                }
            }

            public sealed class Param
            {
                public int Code { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(Param first, Param second);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "/*!helper App.Consts */ delete from Data where Code = /*@ Code */0 and A = /*@ first.Code */0 and B = /*@ second.Code */0"));

        Assert.Empty(result);
    }

    [Fact]
    public void Sda0512PragmaMemberConflictsWithPropertyEmitsErrorAndThrowingImplementation()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            namespace App
            {
                public static class Consts
                {
                    public static int Code => 1;
                }
            }

            public sealed class Param
            {
                public int Code { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(Param parameter);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "/*!helper App.Consts */ delete from Data where Code = /*@ Code */0"));

        Assert.Contains("SDA0512", result);
        Assert.DoesNotContain(result, static x => x.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sda0512PragmaTypeDoesNotConflictWithProperty()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            namespace App.Models
            {
                public enum Status
                {
                    Active,
                    Inactive
                }

                public sealed class Address
                {
                    public string? City { get; set; }
                }

                public sealed class Param
                {
                    public Status Status { get; set; }

                    public Address? Address { get; set; }
                }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(App.Models.Param parameter);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "/*!using App.Models */ delete from Data where Status = /*@ Status */0 and City = /*@ Address.City */'a' /*% if (parameter.Status == Status.Active) { */ and Active = 1 /*% } */"));

        Assert.Empty(result);
    }

    [Fact]
    public void Sda0512PragmaTypeStaticMemberConflictsWithPropertyPath()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            namespace App.Models
            {
                public static class Limit
                {
                    public static int Max => 10;
                }
            }

            public sealed class Range
            {
                public int Max { get; set; }
            }

            public sealed class Param
            {
                public Range? Limit { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(Param parameter);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "/*!using App.Models */ delete from Data where Rows < /*@ Limit.Max */0"));

        Assert.Contains("SDA0512", result);
        Assert.DoesNotContain(result, static x => x.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public void Sda0513PropertyDiffersInCaseFromParameterEmitsWarning()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public int Id { get; set; }

                public int Version { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(Param entity, int? version);
            }
            """;
        var sql = ("Accessor.Update", "update Data set Version = /*@ Version */0 + 1 where Id = /*@ Id */0 /*% if (IsNotNull(version)) { */ and Version = /*@ Version */0 /*% } */");

        var result = GeneratorTestHelper.GetProblemIds(source, sql);
        var diagnostic = GeneratorTestHelper.GetDiagnostics(source, sql).Single(static x => x.Id == "SDA0513");

        Assert.Equal(["SDA0513"], result);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("parameter=[Version], argument=[entity], name=[version]", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void Sda0513InlineSqlPropertyDiffersInCaseFromParameterEmitsWarning()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public int Id { get; set; }

                public int Version { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                [Sql("update Data set Version = Version + 1 where Id = /*@ Id */0 /*% if (IsNotNull(version)) { */ and Version = /*@ Version */0 /*% } */")]
                public partial int Update(Param entity, int? version);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source);

        Assert.Equal(["SDA0513"], result);
    }

    [Fact]
    public void Sda0513PropertyDiffersInCaseFromMemberEmitsWarning()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public int Code { get; set; }

                public int Limit { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                private const int limit = 10;

                [Execute]
                public partial int Delete(Param parameter);
            }
            """;
        var sql = ("Accessor.Delete", "delete from Data where Code = /*@ Code */0 and Rows < /*@ Limit */0");

        var result = GeneratorTestHelper.GetProblemIds(source, sql);
        var diagnostic = GeneratorTestHelper.GetDiagnostics(source, sql).Single(static x => x.Id == "SDA0513");

        Assert.Equal(["SDA0513"], result);
        Assert.Contains("parameter=[Limit], argument=[parameter], name=[limit]", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void Sda0513PropertyDiffersInCaseFromInjectNameEmitsWarning()
    {
        const string source = """
            using System;
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public DateTimeOffset Clock { get; set; }
            }

            [DataAccessor]
            [Inject(typeof(TimeProvider), "clock")]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(Param parameter);
            }
            """;
        var sql = ("Accessor.Delete", "delete from Data where Updated < /*@ Clock */0 and Created < /*@ clock.GetUtcNow() */0");

        var result = GeneratorTestHelper.GetProblemIds(source, sql);
        var diagnostic = GeneratorTestHelper.GetDiagnostics(source, sql).Single(static x => x.Id == "SDA0513");

        Assert.Equal(["SDA0513"], result);
        Assert.Contains("parameter=[Clock], argument=[parameter], name=[clock]", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void Sda0513ParameterNameWithPropertyDoesNotEmitWarning()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public int Id { get; set; }

                public int Version { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(Param entity, int? version);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Update", "update Data set Version = Version + 1 where Id = /*@ Id */0 /*% if (IsNotNull(version)) { */ and Version = /*@ entity.Version */0 /*% } */"));

        Assert.Empty(result);
    }

    [Fact]
    public void Sda0513CancellationTokenDoesNotEmitWarning()
    {
        const string source = """
            using System.Threading;
            using System.Threading.Tasks;
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public string? Token { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                [Sql("delete from Data where Token = /*@ Token */'x'")]
                public partial Task<int> DeleteAsync(Param parameter, CancellationToken token);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source);

        Assert.Empty(result);
    }

    [Fact]
    public void Sda0514MemberHidesPropertyPathEmitsWarning()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Range
            {
                public int Max { get; set; }
            }

            public sealed class Param
            {
                public int Code { get; set; }

                public Range? Limit { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                private static readonly Range Limit = new() { Max = 10 };

                [Execute]
                public partial int Delete(Param first, Param second);
            }
            """;
        var sql = ("Accessor.Delete", "delete from Data where Rows < /*@ Limit.Max */0 and A = /*@ first.Code */0 and B = /*@ second.Code */0");

        var result = GeneratorTestHelper.GetProblemIds(source, sql);
        var diagnostic = GeneratorTestHelper.GetDiagnostics(source, sql).Single(static x => x.Id == "SDA0514");

        Assert.Equal(["SDA0514"], result);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("parameter=[Limit], argument=[first, second]", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void Sda0514MemberHidesOnlyPropertyEmitsWarning()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public int Code { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                private static int Code => 1;

                [Execute]
                public partial int Delete(Param parameter);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where A = /*@ Code */0 and B = /*@ Code */0 and C = /*@ parameter.Code */0"));

        Assert.Equal(["SDA0514"], result);
    }

    [Fact]
    public void Sda0514QualifiedMemberDoesNotEmitWarning()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            public sealed class Param
            {
                public string? Code { get; set; }

                public string? Kind { get; set; }

                public string? Name { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                private static string Kind => "k";

                private string Code => "x";

                [Execute]
                public partial int Update(Param parameter);
            }
            """;

        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Update", "update T set Name = /*@ Name */'a' where Code = /*@ this.Code */'x' and Kind = /*@ Accessor.Kind */'k'"));

        Assert.Empty(result);
    }

    [Fact]
    public void MissingSqlFileLeavesThrowingImplementation()
    {
        // Arrange
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(int id);

                [Execute]
                public partial int Insert(int id);
            }
            """;

        // Act
        var result = GeneratorTestHelper.GetProblemIds(source, ("Accessor.Delete", "delete from Data where Id = /*@ id */0"));

        // Assert
        Assert.Equal(["SDA0406"], result);
    }

    [Fact]
    public void InvalidRegistrationMethodLeavesThrowingImplementation()
    {
        // Arrange
        const string source = """
            using Microsoft.Extensions.DependencyInjection;
            using Smart.Data.Accessor.Attributes;

            internal static partial class Registration
            {
                [DataAccessorRegistration]
                public static partial IServiceCollection AddDataAccessors(this IServiceCollection services, int count);
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Delete(int id);
            }
            """;

        // Act
        var result = GeneratorTestHelper.GetProblemIdsWithServiceCollection(source, ("Accessor.Delete", "delete from Data where Id = /*@ id */0"));

        // Assert
        Assert.Equal(["SDA0601"], result);
    }
}
