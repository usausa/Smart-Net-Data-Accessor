namespace Smart.Data.Accessor.Builders.SqlServer.Generator;

using Microsoft.CodeAnalysis;

using Smart.Data.Accessor.Builders.SqlServer.Generator.Models;
using Smart.Data.Accessor.Shared.Builders;

using SourceGenerateHelper;

// SQL Server 用クエリビルダーの対象メソッドを解析し、OUTPUT を含む操作別モデルと診断を作る。
// Analyzes SQL Server query builder methods and creates operation-specific models, including OUTPUT, and diagnostics.
internal static class SqlServerModelBuilder
{
    private const string Ns = "Smart.Data.Accessor.Attributes.Sql";

    private delegate SqlServerMethodModel? BuildMethod(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics);

    private static readonly (string Attribute, (ParameterPairing Pairing, BuildMethod Build) Target)[] Targets =
    [
        (Ns + "InsertAttribute", (ParameterPairing.ByName, BuildInsert)),
        (Ns + "UpdateAttribute", (ParameterPairing.Entity, BuildUpdate)),
        (Ns + "DeleteAttribute", (ParameterPairing.KeysInOrder, BuildDelete)),
        (Ns + "CountAttribute", (ParameterPairing.None, BuildCount)),
        (Ns + "SelectAttribute", (ParameterPairing.Paging, BuildSelect)),
        (Ns + "SelectSingleAttribute", (ParameterPairing.KeysInOrder, BuildSelectSingle)),
        (Ns + "TruncateAttribute", (ParameterPairing.None, BuildTruncate)),
        (Ns + "MergeAttribute", (ParameterPairing.Entity, BuildMerge))
    ];

    public static SqlServerClassModel Build(GeneratorAttributeSyntaxContext context, CancellationToken cancellation)
    {
        var scan = ClassScanner.ResolveClass(context);
        var diagnostics = new List<DiagnosticInfo>();
        var methods = new List<SqlServerMethodModel>();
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

        return new SqlServerClassModel(
            scan.Namespace,
            scan.ClassName,
            scan.Accessibility,
            new EquatableArray<SqlServerMethodModel>(methods),
            new EquatableArray<DiagnosticInfo>(diagnostics));
    }

    private static SqlServerInsertModel BuildInsert(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
        => new(resolution.MethodName, resolution.Table, resolution.ValueParams, resolution.Columns, resolution.EntityParamName, ReadOutputColumns(matched.Attribute)) { BindMarker = matched.BindMarker };

    private static SqlServerUpdateModel BuildUpdate(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
    {
        if (!resolution.HasEntityType || (resolution.EntityParamName is null))
        {
            diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.SelectColumnsUnresolvable, matched.Location, matched.Method.Name));
        }
        else if (!resolution.Columns.Any(static x => x.Flags.IsKey()))
        {
            diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.KeyRequiredForBuilder, matched.Location, resolution.EntityTypeName!, matched.Method.Name));
        }
        return new(resolution.MethodName, resolution.Table, resolution.ValueParams, resolution.Columns, resolution.EntityParamName, resolution.HasEntityType, ReadOutputColumns(matched.Attribute)) { BindMarker = matched.BindMarker };
    }

    private static SqlServerDeleteModel BuildDelete(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
    {
        if (resolution.HasEntityType && !resolution.Columns.Any(static x => x.Flags.IsKey()))
        {
            diagnostics.Add(new DiagnosticInfo(resolution.EntityParamName is null ? BuilderDiagnostics.NoKeyForBuilder : BuilderDiagnostics.KeyRequiredForBuilder, matched.Location, resolution.EntityTypeName!, matched.Method.Name));
        }
        return new(resolution.MethodName, resolution.Table, resolution.ValueParams, resolution.Conditions, ReadOutputColumns(matched.Attribute)) { BindMarker = matched.BindMarker };
    }

    private static SqlServerCountModel BuildCount(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
        => new(resolution.MethodName, resolution.Table, resolution.ValueParams) { BindMarker = matched.BindMarker };

    private static SqlServerTruncateModel BuildTruncate(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
        => new(resolution.MethodName, resolution.Table, resolution.ValueParams) { BindMarker = matched.BindMarker };

    private static SqlServerSelectModel BuildSelect(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
    {
        if (!resolution.HasEntityType)
        {
            diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.SelectColumnsUnresolvable, matched.Location, matched.Method.Name));
        }
        return new(resolution.MethodName, resolution.Table, resolution.ValueParams, resolution.Columns, resolution.HasEntityType) { BindMarker = matched.BindMarker };
    }

    private static SqlServerSelectSingleModel BuildSelectSingle(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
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

    private static SqlServerMergeModel BuildMerge(MethodResolution resolution, MatchedMethod matched, List<DiagnosticInfo> diagnostics)
    {
        if (!resolution.HasEntityType || (resolution.EntityParamName is null))
        {
            diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.SelectColumnsUnresolvable, matched.Location, matched.Method.Name));
        }
        else if (!resolution.Columns.Any(static x => x.Flags.IsKey()))
        {
            diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.KeyRequiredForBuilder, matched.Location, resolution.EntityTypeName!, matched.Method.Name));
        }
        return new(resolution.MethodName, resolution.Table, resolution.ValueParams, resolution.Columns, resolution.EntityParamName, resolution.HasEntityType, ReadHoldLock(matched.Attribute)) { BindMarker = matched.BindMarker };
    }

    private static bool ReadHoldLock(AttributeData attribute) =>
        attribute.NamedArguments.Any(static x => (x.Key == "HoldLock") && (x.Value.Value is true));

    // SqlServer 固有：属性の Output 名前引数(OUTPUT 句で返す列。カンマ区切り)を読む。未指定・空白は null。
    // SqlServer-specific: read the attribute's Output named argument (columns for the OUTPUT clause, comma-separated). Null when absent/blank.
    private static string? ReadOutputColumns(AttributeData attribute)
    {
        foreach (var namedArgument in attribute.NamedArguments)
        {
            if ((namedArgument.Key == "Output") && (namedArgument.Value.Value is string value) && !String.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }
        return null;
    }
}
