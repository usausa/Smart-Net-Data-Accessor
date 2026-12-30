namespace Smart.Data.Accessor.Generator.Tests;

using Microsoft.CodeAnalysis;

using Smart.Data.Accessor.Builders.MySql.Generator;
using Smart.Data.Accessor.Builders.Postgres.Generator;
using Smart.Data.Accessor.Builders.SqlServer.Generator;
using Smart.Data.Accessor.Generator.Builders;

using SourceGenerateHelper.Testing;

// Runs the Smart.Data.Accessor source generators (core DataAccessorGenerator + the ANSI and
// per-provider QueryBuilderGenerators) together in-memory over the shared test harness, and
// exposes the reported diagnostics and generated sources for assertion.
internal static class GeneratorTestHelper
{
    // Each SQL file is exposed as an AdditionalText under a "Sql" folder so the core generator's
    // resolver picks it up; name it "{ClassName}.{MethodName}" to match a method.
    private static GeneratorTestRunner CreateRunner(IEnumerable<(string Name, string Sql)> sqlFiles)
    {
        var runner = new GeneratorTestRunner(
            new DataAccessorGenerator(),
            new QueryBuilderGenerator(),
            new SqlServerQueryBuilderGenerator(),
            new MySqlQueryBuilderGenerator(),
            new PostgresQueryBuilderGenerator())
            .WithDiagnosticPrefix("SDA", "SDB");

        return AddSqlFiles(runner, sqlFiles);
    }

    private static GeneratorTestRunner AddSqlFiles(
        GeneratorTestRunner runner, IEnumerable<(string Name, string Sql)> sqlFiles)
    {
        foreach (var (name, sql) in sqlFiles)
        {
            runner.WithAdditionalText($"/proj/Sql/{name}.sql", sql);
        }

        return runner;
    }

    // 生成コードを加えた Compilation の実コンパイル検証を行う：生成コードに CS エラーがあれば即例外で
    // fail させる(過去に「生成断念→CS8795 多発」を文字列 assert が素通しした既知のハーネス限界の解消)。
    // ジェネレータが Error 診断を出したケースは生成が意図的に不完全なので検証をスキップする。
    // Also verifies that the generated code actually COMPILES (adding it to the compilation and
    // failing on any CS error) — closing the known harness gap where "generation aborted → a flood
    // of CS8795" slipped past string assertions. When the generators reported an Error diagnostic,
    // generation is intentionally incomplete and the check is skipped.
    internal static GeneratorTestResult Run(string source, params (string Name, string Sql)[] sqlFiles) =>
        CreateRunner(sqlFiles).VerifyCompiles().Run(source);

    internal static GeneratorTestResult RunWithUnsafe(string source, params (string Name, string Sql)[] sqlFiles) =>
        CreateRunner(sqlFiles).VerifyCompiles().WithAllowUnsafe().Run(source);

    // Only the SDA####/SDB#### diagnostics the generators report.
    // 診断シナリオは生成が意図的に壊れる(partial 実装なし等)ため実コンパイル検証はしない。
    // Diagnostic scenarios intentionally leave generation incomplete (missing partial implementations
    // etc.), so the compile verification is not applied here.
    internal static IReadOnlyList<Diagnostic> GetDiagnostics(string source, params (string Name, string Sql)[] sqlFiles) =>
        CreateRunner(sqlFiles).GetDiagnostics(source);

    // 抑止されていない診断・生成器の例外・コンパイルエラー・生成ファイルの警告の ID。
    // The IDs of the unsuppressed diagnostics, generator exceptions, compilation errors and warnings in generated files.
    internal static IReadOnlyList<string> GetProblemIds(string source, params (string Name, string Sql)[] sqlFiles) =>
        [.. CreateRunner(sqlFiles).GetProblems(source).Select(static x => x.Id)];

    internal static IReadOnlyList<string> GetProblemIdsWithoutImplementationOutput(string source, params (string Name, string Sql)[] sqlFiles) =>
        [.. CreateRunner(sqlFiles).WithDisabledOutputs(IncrementalGeneratorOutputKind.Implementation).GetProblems(source).Select(static x => x.Id)];

    // テストのアセンブリの型を、参照アセンブリの型として見せて実行する。
    // Runs with the types of the test assembly visible as those of a referenced assembly.
    internal static GeneratorTestResult RunWithTestAssembly(string source, params (string Name, string Sql)[] sqlFiles) =>
        CreateRunner(sqlFiles).WithReference(typeof(GeneratorTestHelper).Assembly).VerifyCompiles().Run(source);

    // For incremental-cache regression tests: a driver with step tracking enabled plus the
    // compilation. Only the core DataAccessorGenerator is wired (the unit under test).
    internal static (GeneratorDriver Driver, Compilation Compilation) CreateTrackingDriver(
        string source, params (string Name, string Sql)[] sqlFiles) =>
        AddSqlFiles(new GeneratorTestRunner(new DataAccessorGenerator()).WithTracking(), sqlFiles)
            .CreateDriver(source);

    // For Builder incremental-cache regression tests: a driver with step tracking enabled wiring
    // the (ANSI) QueryBuilderGenerator. The Builder generators have no .sql dependency, so no
    // AdditionalText is needed.
    internal static (GeneratorDriver Driver, Compilation Compilation) CreateBuilderTrackingDriver(string source) =>
        new GeneratorTestRunner(new QueryBuilderGenerator()).WithTracking().CreateDriver(source);

    internal static IncrementalRunResult RunIncremental(
        string source, string addedSource, params (string Name, string Sql)[] sqlFiles) =>
        AddSqlFiles(new GeneratorTestRunner(new DataAccessorGenerator()).WithTracking(), sqlFiles)
            .RunIncremental(source, addedSource);

    // [DataAccessorRegistration] scenarios declare IServiceCollection extension methods and the generated
    // implementation calls the M.E.DI registration extensions, so the abstractions assembly is referenced.
    private static GeneratorTestRunner WithServiceCollection(GeneratorTestRunner runner) =>
        runner.WithReference(typeof(Microsoft.Extensions.DependencyInjection.IServiceCollection).Assembly);

    internal static GeneratorTestResult RunWithServiceCollection(string source, params (string Name, string Sql)[] sqlFiles) =>
        WithServiceCollection(CreateRunner(sqlFiles)).VerifyCompiles().Run(source);

    internal static IReadOnlyList<Diagnostic> GetDiagnosticsWithServiceCollection(string source, params (string Name, string Sql)[] sqlFiles) =>
        WithServiceCollection(CreateRunner(sqlFiles)).GetDiagnostics(source);

    internal static IReadOnlyList<string> GetProblemIdsWithServiceCollection(string source, params (string Name, string Sql)[] sqlFiles) =>
        [.. WithServiceCollection(CreateRunner(sqlFiles)).GetProblems(source).Select(static x => x.Id)];

    // MSBuild プロパティを 1 つ与えて生成器の診断を得る。
    // The generator diagnostics with one MSBuild property given.
    internal static IReadOnlyList<Diagnostic> GetDiagnosticsWithProperty(string property, string value, string source, params (string Name, string Sql)[] sqlFiles) =>
        CreateRunner(sqlFiles).WithGlobalOption($"build_property.{property}", value).GetDiagnostics(source);

    internal static GeneratorTestResult RunWithProperty(string property, string value, string source, string path, string sql) =>
        CreateRunner([]).WithAdditionalText(path, sql).WithGlobalOption($"build_property.{property}", value).VerifyCompiles().Run(source);

    internal static IncrementalRunResult RunIncrementalWithServiceCollection(
        string source, string addedSource, params (string Name, string Sql)[] sqlFiles) =>
        WithServiceCollection(AddSqlFiles(new GeneratorTestRunner(new DataAccessorGenerator()).WithTracking(), sqlFiles))
            .RunIncremental(source, addedSource);

    internal static IncrementalRunResult RunIncrementalBuilder(string source, string addedSource) =>
        new GeneratorTestRunner(new QueryBuilderGenerator()).WithTracking().RunIncremental(source, addedSource);
}
