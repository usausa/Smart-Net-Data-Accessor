namespace Smart.Data.Accessor.Generator.Builders;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Smart.Data.Accessor.Shared.Builders;

using SourceGenerateHelper;

// 標準のクエリビルダー属性を持つアクセサを検出し、SQL 構築用ヘルパーと診断を生成する。
// Detects accessors with standard query builder attributes and generates SQL-building helpers and diagnostics.
[Generator]
public sealed class QueryBuilderGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var provider = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                ClassScanner.DataAccessorAttributeName,
                static (node, _) => node is ClassDeclarationSyntax,
                static (context, cancellation) => StandardModelBuilder.Build(context, cancellation))
            .WithTrackingName(ClassScanner.TrackingName);

        context.ReportDiagnostics(provider.SelectMany(static (model, _) => model.Diagnostics));
        var models = provider
            .Collect()
            .SelectMany(static (models, _) => SourceOutput.SelectModels(models, static x => (x.Namespace, x.ClassName)));
        context.RegisterSourceOutput(models, static (productionContext, model) =>
            SourceOutput.Emit(productionContext, model.Namespace, model.ClassName, model.Accessibility, model.Methods, StandardSourceBuilder.EmitMethod, string.Empty));
    }
}
