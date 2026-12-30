namespace Smart.Data.Accessor.Generator.Tests;

public sealed class AccessorDeclarationTests
{
    [Theory]
    [InlineData("target", "public int target { get; set; }")]
    [InlineData("target", "private int target;")]
    [InlineData("target", "private void target() { }")]
    [InlineData("target", "private event Action? target;")]
    [InlineData("target", "private sealed class target;")]
    [InlineData("Execute", "")]
    [InlineData("Accessor", "")]
    public void InjectNameOfMemberIsReported(string name, string member)
    {
        var source = $$"""
            using System;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            [Inject(typeof(object), "{{name}}")]
            internal sealed partial class Accessor
            {
                {{member}}

                [Execute]
                public partial int Execute();
            }
            """;

        Assert.Equal(["SDA0008"], GeneratorTestHelper.GetProblemIds(source, ("Accessor.Execute", "delete from T")).Where(static x => x.StartsWith("SDA", StringComparison.Ordinal) || x.StartsWith("CS8", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("List<int>")]
    [InlineData("ICollection<int>")]
    [InlineData("IEnumerable<int>")]
    [InlineData("Task<List<int>>")]
    [InlineData("ValueTask<List<int>>")]
    [InlineData("List<byte[]>")]
    public void ExecuteScalarOfCollectionIsReported(string type)
    {
        var source = $$"""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [ExecuteScalar]
                public partial {{type}} Count();
            }
            """;

        Assert.Equal(["SDA0301"], GeneratorTestHelper.GetProblemIds(source, ("Accessor.Count", "select count(*) from T")));
    }

    private const string SharedServiceSource = """
        using Microsoft.Extensions.DependencyInjection;
        using Smart.Data.Accessor.Attributes;

        namespace Demo;

        internal interface IAccessor
        {
            int Execute();
        }

        [DataAccessor]
        internal sealed partial class FirstAccessor : IAccessor
        {
            [Execute]
            [Sql("delete from A")]
            public partial int Execute();
        }

        [DataAccessor]
        internal sealed partial class SecondAccessor : IAccessor
        {
            [Execute]
            [Sql("delete from B")]
            public partial int Execute();
        }

        """;

    [Fact]
    public void ServiceTypeOfTwoAccessorsIsReported()
    {
        var diagnostic = Assert.Single(GeneratorTestHelper.GetDiagnosticsWithServiceCollection(SharedServiceSource));

        Assert.Equal("SDA0017", diagnostic.Id);
        Assert.Contains("type=[Demo.IAccessor], class=[Demo.FirstAccessor], registered=[Demo.SecondAccessor]", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    // The registration method registers both, and the container can return them all
    [Fact]
    public void ServiceTypeOfTwoAccessorsIsNotReportedWithRegistrationMethod()
    {
        const string source = SharedServiceSource + """
            internal static partial class ServiceCollectionExtensions
            {
                [DataAccessorRegistration]
                public static partial IServiceCollection AddAccessors(this IServiceCollection services);
            }
            """;

        Assert.Empty(GeneratorTestHelper.GetProblemIdsWithServiceCollection(source));
    }

    [Theory]
    [InlineData("Insert")]
    [InlineData("MySqlInsert")]
    [InlineData("MySqlInsertIgnore")]
    [InlineData("PgInsert")]
    [InlineData("SqlInsert")]
    public void BuilderNamesOfKeywordsAreEscaped(string attribute)
    {
        var source = $$"""
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            namespace Demo;

            internal sealed class Entity
            {
                public int @class { get; set; }

                public string? @event { get; set; }
            }

            [DataAccessor]
            internal sealed partial class @void
            {
                [Execute]
                [{{attribute}}(typeof(Entity))]
                public partial int @if(DbConnection @new, Entity @value);
            }
            """;

        Assert.Empty(GeneratorTestHelper.GetProblemIds(source));
    }

    [Theory]
    [InlineData("Insert")]
    [InlineData("MySqlInsert")]
    [InlineData("PgInsert")]
    [InlineData("SqlInsert")]
    public void BuilderClassNamesDifferingOnlyInCaseGenerateFirstOnly(string attribute)
    {
        var source = $$"""
            using System.Data.Common;
            using Smart.Data.Accessor.Attributes;

            namespace Demo;

            internal sealed class Entity
            {
                public int Id { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                [{{attribute}}(typeof(Entity))]
                public partial int Insert(DbConnection con, Entity entity);
            }

            [DataAccessor]
            internal sealed partial class accessor
            {
                [Execute]
                [{{attribute}}(typeof(Entity))]
                public partial int Insert(DbConnection con, Entity entity);
            }
            """;

        var problems = GeneratorTestHelper.GetProblemIds(source);

        Assert.Contains("SDA0016", problems);
        Assert.DoesNotContain("CS8785", problems);
        Assert.Single(problems, static x => x == "CS8795");
    }

    // A '#' starts a comment in the file the build passes the property with, so the value is given in Base64
    [Fact]
    public void SqlFolderIsReadFromBase64()
    {
        const string source = """
            using Smart.Data.Accessor.Attributes;

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Execute();
            }
            """;

        var result = GeneratorTestHelper.RunWithProperty(
            "_SmartDataAccessor_SqlFolder",
            Convert.ToBase64String("C#Sql"u8),
            source,
            "/proj/C#Sql/Accessor.Execute.sql",
            "delete from T");

        Assert.Empty(result.Problems);
        Assert.Contains("\"delete from T\"", result.AllGeneratedText, StringComparison.Ordinal);
    }
}
