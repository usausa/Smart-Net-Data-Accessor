namespace Smart.Data.Accessor.Generator.Tests;

public sealed class MemberBindingGeneratedCodeTests
{
    private const string Header = """
        using System;
        using System.Data;
        using Smart.Data.Accessor.Attributes;
        using Smart.Data.Accessor.Converters;

        internal sealed class TicksConverter : IValueConverter<long, DateTime>
        {
            public static DateTime FromDb(long value) => new(value, DateTimeKind.Utc);
            public static long ToDb(DateTime value) => value.Ticks;
        }

        internal enum Status
        {
            A,
            B
        }
        """;

    [Fact]
    public void PropertyConverterAppliesToMemberReference()
    {
        var source = Header + """

            internal sealed class Entity
            {
                [TypeHandler(typeof(TicksConverter))]
                public DateTime At { get; set; }

                [TypeHandler(typeof(TicksConverter))]
                public DateTime? EndAt { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T (At, EndAt) values (/*@ entity.At */0, /*@ entity.EndAt */0)")).AllGeneratedText;

        Assert.Contains("AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@p0\", entity.At);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@p1\", entity.EndAt);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertyConverterAppliesToImplicitReference()
    {
        var source = Header + """

            internal sealed class Entity
            {
                public long Id { get; set; }

                [TypeHandler(typeof(TicksConverter))]
                public DateTime At { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Update", "update T set At = /*@ At */0 where Id = /*@ Id */0")).AllGeneratedText;

        Assert.Contains("AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@p0\", entity.At);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p1\", entity.Id);", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "[TypeHandler(typeof(TicksConverter))]")]
    [InlineData("[TypeHandler(typeof(TicksConverter))]", "")]
    [InlineData("[ExecuteConfig(typeof(Profile))]", "")]
    public void ScopeConverterAppliesToMemberReference(string classAttribute, string methodAttribute)
    {
        var source = Header + $$"""

            internal sealed class Entity
            {
                public DateTime At { get; set; }
            }

            [AccessorProfile]
            [TypeHandler(typeof(TicksConverter))]
            internal static class Profile;

            [DataAccessor]
            {{classAttribute}}
            internal sealed partial class Accessor
            {
                [Execute]
                {{methodAttribute}}
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T (At) values (/*@ entity.At */0)")).AllGeneratedText;

        Assert.Contains("AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@p0\", entity.At);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void EnumPropertyBindsViaUnderlyingCast()
    {
        var source = Header + """

            internal sealed class Entity
            {
                public Status Kind { get; set; }

                public Status? NextKind { get; set; }
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Update", "update T set Kind = /*@ entity.Kind */0, NextKind = /*@ NextKind */0")).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", (object?)(int)entity.Kind);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p1\", (entity.NextKind.HasValue ? (object?)(int)entity.NextKind.Value : null));", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TypeMapAndDbTypeApplyToMemberReference()
    {
        var source = Header + """

            internal sealed class Entity
            {
                public DateTime At { get; set; }

                [DbType(DbType.Date)]
                public DateTime Day { get; set; }

                [AnsiString]
                [SqlSize(20)]
                public string Code { get; set; } = string.Empty;

                public string Name { get; set; } = string.Empty;
            }

            [DataAccessor]
            [TypeMap(typeof(DateTime), DbType.DateTime2)]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T values (/*@ entity.At */0, /*@ entity.Day */0, /*@ entity.Code */'', /*@ Name */'')")).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", entity.At, (global::System.Data.DbType)26);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p1\", entity.Day, (global::System.Data.DbType)5);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p2\", entity.Code, global::System.Data.DbType.AnsiString, 20);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p3\", entity.Name);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ConverterTakesPrecedenceOverTypeMapForMemberReference()
    {
        var source = Header + """

            internal sealed class Entity
            {
                public DateTime At { get; set; }
            }

            [DataAccessor]
            [TypeHandler(typeof(TicksConverter))]
            [TypeMap(typeof(DateTime), DbType.DateTime2)]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert(Entity entity);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T (At) values (/*@ entity.At */0)")).AllGeneratedText;

        Assert.Contains("AddInParameter<global::TicksConverter, long, global::System.DateTime>(__cmd, \"@p0\", entity.At);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ConversionIsNotAppliedBeyondDirectProperty()
    {
        var source = Header + """

            internal sealed class Child
            {
                [TypeHandler(typeof(TicksConverter))]
                public DateTime At { get; set; }
            }

            internal sealed class Entity
            {
                [TypeHandler(typeof(TicksConverter))]
                public DateTime At { get; set; }

                public Child Child { get; set; } = new();
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert(Entity entity, [TypeHandler(typeof(TicksConverter))] DateTime at);
            }
            """;

        var text = GeneratorTestHelper.Run(source, ("Accessor.Insert", "insert into T values (/*@ entity.Child.At */0, /*@ entity.At.Date */0, /*@ entity.At.ToUniversalTime() */0, /*@ at.Date */0)")).AllGeneratedText;

        Assert.Contains("AddInParameter(__cmd, \"@p0\", entity.Child.At);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p1\", entity.At.Date);", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p2\", entity.At.ToUniversalTime());", text, StringComparison.Ordinal);
        Assert.Contains("AddInParameter(__cmd, \"@p3\", at.Date);", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ConverterMismatchIsReportedOnlyForReferencedMember()
    {
        var source = Header + """

            internal sealed class LongToIntConverter : IValueConverter<long, int>
            {
                public static int FromDb(long value) => (int)value;
                public static long ToDb(int value) => value;
            }

            internal sealed class Entity
            {
                public long Id { get; set; }

                [TypeHandler(typeof(LongToIntConverter))]
                public string Value { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Update(Entity entity);
            }
            """;

        var referenced = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Update", "update T set Value = /*@ entity.Value */'' where Id = /*@ entity.Id */0"));
        var unreferenced = GeneratorTestHelper.GetDiagnostics(source, ("Accessor.Update", "update T set Id = /*@ entity.Id */0"));

        Assert.Single(referenced, static x => x.Id == "SDA0305");
        Assert.DoesNotContain(unreferenced, static x => x.Id == "SDA0305");
    }

    [Fact]
    public void UndefinedDbTypeOfReferencedMemberIsReportedOnce()
    {
        var source = Header + """

            internal sealed class Entity
            {
                [DbType((DbType)999)]
                public string Code { get; set; } = string.Empty;
            }

            [DataAccessor]
            internal sealed partial class Accessor
            {
                [Execute]
                public partial int Insert(Entity entity);

                [Execute]
                public partial int Update(Entity entity);
            }
            """;

        var diagnostics = GeneratorTestHelper.GetDiagnostics(
            source,
            ("Accessor.Insert", "insert into T (Code) values (/*@ entity.Code */'')"),
            ("Accessor.Update", "update T set Code = /*@ Code */'' where Code = /*@ entity.Code */''"));

        Assert.Single(diagnostics, static x => x.Id == "SDA0006");
    }
}
