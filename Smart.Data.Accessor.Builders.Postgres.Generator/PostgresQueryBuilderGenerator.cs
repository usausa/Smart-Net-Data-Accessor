namespace Smart.Data.Accessor.Builders.Postgres.Generator;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Smart.Data.Accessor.Shared.Builders;

using SourceGenerateHelper;

// PostgreSQL 用クエリビルダー属性を持つアクセサを検出し、SQL 構築用ヘルパーと診断を生成する。
// Detects accessors with PostgreSQL query builder attributes and generates SQL-building helpers and diagnostics.
[Generator]
public sealed class PostgresQueryBuilderGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var provider = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                ClassScanner.DataAccessorAttributeName,
                static (node, _) => node is ClassDeclarationSyntax,
                static (context, cancellation) => PostgresModelBuilder.Build(context, cancellation))
            .WithTrackingName(ClassScanner.TrackingName);

        context.ReportDiagnostics(provider.SelectMany(static (model, _) => model.Diagnostics));
        var models = provider
            .Collect()
            .SelectMany(static (models, _) => SourceOutput.SelectModels(models, static x => (x.Namespace, x.ClassName)));
        context.RegisterSourceOutput(models, static (productionContext, model) =>
            SourceOutput.Emit(productionContext, model.Namespace, model.ClassName, model.Accessibility, model.Methods, PostgresSourceBuilder.EmitMethod, ".Postgres"));
    }
}
