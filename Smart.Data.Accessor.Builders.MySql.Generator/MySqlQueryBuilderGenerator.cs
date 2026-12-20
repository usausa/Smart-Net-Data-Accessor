namespace Smart.Data.Accessor.Builders.MySql.Generator;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Smart.Data.Accessor.Shared.Builders;

using SourceGenerateHelper;

// MySQL 用クエリビルダー属性を持つアクセサを検出し、SQL 構築用ヘルパーと診断を生成する。
// Detects accessors with MySQL query builder attributes and generates SQL-building helpers and diagnostics.
[Generator]
public sealed class MySqlQueryBuilderGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var provider = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                ClassScanner.DataAccessorAttributeName,
                static (node, _) => node is ClassDeclarationSyntax,
                static (context, cancellation) => MySqlModelBuilder.Build(context, cancellation))
            .WithTrackingName(ClassScanner.TrackingName);
        var treeProvider = context.ForAttributeWithMetadataNameSyntaxTrees(
            ClassScanner.DataAccessorAttributeName,
            static (node, _) => node is ClassDeclarationSyntax);

        context.RegisterSourceOutput(provider.Combine(treeProvider), static (productionContext, pair) =>
            productionContext.ReportDiagnostics(pair.Left.Diagnostics, pair.Right));
        context.RegisterSourceOutput(provider, static (productionContext, model) =>
            SourceOutput.Emit(productionContext, model.Namespace, model.ClassName, model.Accessibility, model.Methods, MySqlSourceBuilder.EmitMethod, ".MySql"));
    }
}
