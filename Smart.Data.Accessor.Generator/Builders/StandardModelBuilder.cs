namespace Smart.Data.Accessor.Generator.Builders;

using Microsoft.CodeAnalysis;

using Smart.Data.Accessor.Generator.Builders.Models;
using Smart.Data.Accessor.Shared.Builders;

using SourceGenerateHelper;

// 標準クエリビルダーの対象メソッドを解析し、SQL の種類に応じたモデルと診断を作る。
// Analyzes standard query builder methods and creates operation-specific models and diagnostics.
internal static class StandardModelBuilder
{
    private const string Ns = "Smart.Data.Accessor.Attributes.";

    private delegate StandardMethodModel? BuildMethod(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics);

    private static readonly (string Attribute, (ParameterPairing Pairing, BuildMethod Build) Target)[] Targets =
    [
        (Ns + "InsertAttribute", (ParameterPairing.ByName, BuildInsert)),
        (Ns + "UpdateAttribute", (ParameterPairing.Entity, BuildUpdate)),
        (Ns + "DeleteAttribute", (ParameterPairing.KeysInOrder, BuildDelete)),
        (Ns + "CountAttribute", (ParameterPairing.None, BuildCount)),
        (Ns + "SelectAttribute", (ParameterPairing.Paging, BuildSelect)),
        (Ns + "SelectSingleAttribute", (ParameterPairing.KeysInOrder, BuildSelectSingle)),
        (Ns + "TruncateAttribute", (ParameterPairing.None, BuildTruncate))
    ];

    public static StandardClassModel Build(GeneratorAttributeSyntaxContext context, CancellationToken cancellation)
    {
        var scan = ClassScanner.ResolveClass(context);
        var diagnostics = new List<DiagnosticInfo>();
        var methods = new List<StandardMethodModel>();
        foreach (var (matched, (pairing, build)) in ClassScanner.EnumerateMethods(scan, Targets, diagnostics))
        {
            cancellation.ThrowIfCancellationRequested();
            var resolution = MethodResolver.Resolve(in scan, matched.Method, matched.Attribute, pairing, matched.Naming, diagnostics, matched.Location);
            if (resolution is null)
            {
                continue;
            }
            var model = build(resolution, matched, diagnostics);
            if (model is not null)
            {
                methods.Add(model);
            }
        }

        return new StandardClassModel(
            scan.Namespace,
            scan.ClassName,
            scan.Accessibility,
            new EquatableArray<StandardMethodModel>(methods),
            new EquatableArray<DiagnosticInfo>(diagnostics));
    }

    private static InsertModel BuildInsert(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
        => new(resolution.MethodName, resolution.Table, resolution.ValueParams, resolution.Columns, resolution.EntityParamName) { BindMarker = matched.BindMarker };

    private static UpdateModel BuildUpdate(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
    {
        // Update はエンティティ実体とキー([Key])が無いと SET/WHERE を組めないためエラーにする。
        // Update needs an entity instance and a key ([Key]) to build SET/WHERE, so it is an error when absent.
        if (!resolution.HasEntityType || (resolution.EntityParamName is null))
        {
            diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.SelectColumnsUnresolvable, matched.Location, matched.Method.Name));
        }
        else if (!resolution.Columns.Any(static x => x.Flags.IsKey()))
        {
            diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.KeyRequiredForBuilder, matched.Location, resolution.EntityTypeName!, matched.Method.Name));
        }
        return new(resolution.MethodName, resolution.Table, resolution.ValueParams, resolution.Columns, resolution.EntityParamName, resolution.HasEntityType) { BindMarker = matched.BindMarker };
    }

    private static DeleteModel BuildDelete(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
    {
        if (resolution.HasEntityType && !resolution.Columns.Any(static x => x.Flags.IsKey()))
        {
            diagnostics.Add(new DiagnosticInfo(resolution.EntityParamName is null ? BuilderDiagnostics.NoKeyForBuilder : BuilderDiagnostics.KeyRequiredForBuilder, matched.Location, resolution.EntityTypeName!, matched.Method.Name));
        }
        return new(resolution.MethodName, resolution.Table, resolution.ValueParams, resolution.Conditions) { BindMarker = matched.BindMarker };
    }

    private static CountModel BuildCount(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
        => new(resolution.MethodName, resolution.Table, resolution.ValueParams) { BindMarker = matched.BindMarker };

    private static TruncateModel BuildTruncate(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
        => new(resolution.MethodName, resolution.Table, resolution.ValueParams) { BindMarker = matched.BindMarker };

    private static SelectModel BuildSelect(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
    {
        if (!resolution.HasEntityType)
        {
            diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.SelectColumnsUnresolvable, matched.Location, matched.Method.Name));
        }
        return new(resolution.MethodName, resolution.Table, resolution.ValueParams, resolution.Columns, resolution.HasEntityType) { BindMarker = matched.BindMarker };
    }

    private static SelectSingleModel BuildSelectSingle(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
    {
        if (!resolution.HasEntityType)
        {
            diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.SelectColumnsUnresolvable, matched.Location, matched.Method.Name));
        }
        else if (!resolution.Columns.Any(static x => x.Flags.IsKey()))
        {
            diagnostics.Add(new DiagnosticInfo(resolution.EntityParamName is null ? BuilderDiagnostics.NoKeyForBuilder : BuilderDiagnostics.KeyRequiredForBuilder, matched.Location, resolution.EntityTypeName!, matched.Method.Name));
        }
        return new(resolution.MethodName, resolution.Table, resolution.ValueParams, resolution.Conditions, resolution.Columns, resolution.HasEntityType) { BindMarker = matched.BindMarker };
    }
}
