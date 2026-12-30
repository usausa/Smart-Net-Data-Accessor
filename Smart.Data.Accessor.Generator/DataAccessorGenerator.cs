namespace Smart.Data.Accessor.Generator;

using System.Collections.Immutable;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using Smart.Data.Accessor.Generator.Models;

using SourceGenerateHelper;

// アクセサ宣言、SQL、生成オプションを増分パイプラインに取り込み、
// アクセサ実装と登録用コードの生成および診断の出力を調整する。
// Coordinates an incremental pipeline for accessor declarations, SQL, and options,
// producing accessor implementations, registration code, and diagnostics.
[Generator]
public sealed class DataAccessorGenerator : IIncrementalGenerator
{
    private const string SqlFolderProperty = "_SmartDataAccessor_SqlFolder";
    private const string SkipLocalsInitProperty = "SmartDataAccessor_SkipLocalsInit";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // 生成オプションを検証し、安全でないコードが許可されている場合だけ SkipLocalsInit を有効にする。
        // Validate generation options and enable SkipLocalsInit only when unsafe code is allowed.
        var optionResultProvider = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) => SelectOption(provider));
        context.ReportDiagnostics(optionResultProvider.SelectMany(static (result, _) => result.Diagnostics));
        var optionProvider = optionResultProvider
            .Select(static (result, _) => result.Value);

        var allowUnsafeProvider = context.CompilationProvider
            .Select(static (compilation, _) => compilation.Options is CSharpCompilationOptions { AllowUnsafe: true });
        var emitOptionProvider = optionProvider
            .Combine(allowUnsafeProvider)
            .Select(static (pair, _) => pair.Left with { SkipLocalsInit = pair.Left.SkipLocalsInit && pair.Right });

        // 指定された SQL フォルダの追加ファイルだけを、アクセサの SQL 解決に渡す。
        // Supply only additional files in the configured SQL folder for SQL resolution.
        var sqlFiles = context.AdditionalTextsProvider
            .Combine(optionProvider)
            .SelectMany(static (pair, cancellation) => ReadSqlFile(pair.Left, pair.Right.SqlFolder, cancellation))
            .Collect();

        // 宣言からアクセサ単位のモデルを作り、SQL と参照を後段で解決する。
        // 入力ごとに処理を分けることで、変更されていない段階の結果を再利用する。
        // Build per-accessor models from declarations, then resolve SQL and references in later stages.
        // Separating inputs allows unchanged stages to reuse cached results.
        var classResults = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                AccessorModelBuilder.DataAccessorAttributeName,
                static (x, _) => x is ClassDeclarationSyntax or RecordDeclarationSyntax,
                static (context, _) => AccessorModelBuilder.BuildClassResult(context))
            .WithTrackingName("AccessorClassResult");

        var completed = classResults
            .Combine(sqlFiles)
            .Select(static (pair, cancellation) => AccessorModelBuilder.CompleteModel(pair.Left, pair.Right, cancellation))
            .Combine(context.CompilationProvider)
            .Select(static (pair, cancellation) => AccessorModelBuilder.ResolveReferences(pair.Left, pair.Right, cancellation))
            .WithTrackingName("AccessorCompleted");

        var collected = completed.Collect();
        var accessors = collected
            .SelectMany(static (results, _) => SelectAccessors(results))
            .WithTrackingName("Accessors");

        // 実装はアクセサ単位で出力し、変更のないアクセサの再生成を避ける。
        // Emit implementations per accessor so unchanged accessors are not regenerated.
        context.RegisterSourceOutput(
            accessors.Combine(emitOptionProvider),
            static (productionContext, pair) => EmitAccessor(productionContext, pair.Left, pair.Right));

        // 登録コードはアクセサ全体の集合を使うため、個別の実装とは別に集約して生成する。
        // Generate registration code separately from the individual implementations because it uses the full accessor set.
        var registryEntries = accessors
            .Select(static (model, _) => CreateRegistryEntry(model))
            .Collect();
        context.RegisterSourceOutput(registryEntries, static (productionContext, all) => EmitRegistry(productionContext, all));

        // 登録メソッドの宣言を検証し、同じアクセサ集合に基づく実装を生成する。
        // Validate registration declarations and generate implementations from the same accessor set.
        var registrationMethods = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                RegistrationModelBuilder.DataAccessorRegistrationAttributeName,
                static (x, _) => x is MethodDeclarationSyntax,
                static (context, _) => RegistrationModelBuilder.BuildMethodResult(context))
            .WithTrackingName("RegistrationMethodResult")
            .Collect();
        var hasRegistration = registrationMethods
            .Select(static (results, _) => results.Any(static x => x.HasValue));
        context.ReportDiagnostics(collected
            .Combine(hasRegistration)
            .SelectMany(static (pair, _) => SelectDiagnostics(pair.Left, pair.Right)));

        var registrations = registrationMethods
            .Combine(registryEntries)
            .Select(static (pair, _) => BuildRegistrations(pair.Left, pair.Right));
        context.ReportDiagnostics(registrations.SelectMany(static (x, _) => x.Diagnostics));
        context.RegisterSourceOutput(
            registrations.SelectMany(static (x, _) => x.Sources),
            static (productionContext, source) => productionContext.AddSource(source.HintName, SourceText.From(source.Source, Encoding.UTF8)));
    }

    private static Result<OptionModel> SelectOption(AnalyzerConfigOptionsProvider provider)
    {
        var diagnostics = new List<DiagnosticInfo>();
        var folder = provider.GlobalOptions.GetBase64BuildProperty(SqlFolderProperty);
        var sqlFolder = String.IsNullOrWhiteSpace(folder) ? OptionModel.Default.SqlFolder : folder!;
        // SDA0012: Use the default and warn if the option is invalid.
        // SDA0012: オプションが無効なら既定値を使い、警告する。
        if (!provider.GlobalOptions.TryGetBuildProperty<bool>(SkipLocalsInitProperty, out var skipLocalsInit, out var invalidValue))
        {
            skipLocalsInit = OptionModel.Default.SkipLocalsInit;
            if (invalidValue is not null)
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.InvalidPropertyValue, null, SkipLocalsInitProperty, invalidValue));
            }
        }
        return new Result<OptionModel>(new OptionModel(sqlFolder, skipLocalsInit), new EquatableArray<DiagnosticInfo>(diagnostics));
    }

    private static ImmutableArray<(string Path, string Text)> ReadSqlFile(AdditionalText file, string sqlFolder, CancellationToken cancellation) =>
        file.Path.EndsWith(".sql", StringComparison.OrdinalIgnoreCase) &&
        String.Equals(Path.GetFileName(Path.GetDirectoryName(file.Path)), sqlFolder, StringComparison.OrdinalIgnoreCase)
            ? [(Path.GetFileNameWithoutExtension(file.Path), file.GetText(cancellation)?.ToString() ?? string.Empty)]
            : [];

    private static void EmitAccessor(SourceProductionContext context, AccessorModel model, OptionModel option)
    {
        var source = AccessorSourceBuilder.Emit(model, option);
        context.AddSource(GetHintName(model), SourceText.From(source, Encoding.UTF8));
    }

    // 既存の生成ファイル名との互換性のため、グローバル名前空間も名前に含める。
    // Include the global namespace in the name for compatibility with existing generated file names.
    private static string GetHintName(AccessorModel model) =>
        HintNameBuilder.Build(String.IsNullOrEmpty(model.Namespace) ? "global" : model.Namespace, model.ClassName);

    private static string GetClassName(string ns, string className) =>
        String.IsNullOrEmpty(ns) ? className : $"{ns}.{className}";

    private static IEnumerable<AccessorModel> SelectAccessors(ImmutableArray<Result<AccessorModel>> results)
    {
        var collisions = HintNameBuilder.FindCollisions(results.SelectValue(), GetHintName);
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var model in results.SelectValue())
        {
            var hintName = GetHintName(model);
            if (!collisions.ContainsKey(hintName) && emitted.Add(hintName))
            {
                yield return model;
            }
        }
    }

    private static IEnumerable<DiagnosticInfo> SelectDiagnostics(ImmutableArray<Result<AccessorModel>> results, bool hasRegistration) =>
        results.SelectDiagnostics()
            .Concat(HintNameBuilder.FindCollisions(results.SelectValue(), GetHintName).Values
                .Select(static x => new DiagnosticInfo(
                    Diagnostics.HintNameCollision,
                    x.Item.Location,
                    GetClassName(x.Item.Namespace, x.Item.ClassName),
                    GetClassName(x.Other.Namespace, x.Other.ClassName))))
            .Concat(hasRegistration ? [] : SelectServiceTypeDiagnostics(results))
            .Distinct();

    // SDA0017: The module initializer registers one accessor per service type, so the last one wins.
    // SDA0017: モジュール初期化子での登録はサービスの型ごとに 1 つなので、最後のアクセサだけが残る。
    private static IEnumerable<DiagnosticInfo> SelectServiceTypeDiagnostics(ImmutableArray<Result<AccessorModel>> results)
    {
        foreach (var group in SelectAccessors(results).Where(static x => x.ServiceTypeFullName is not null).GroupBy(static x => x.ServiceTypeFullName!, StringComparer.Ordinal))
        {
            var models = group.ToList();
            var registered = models[^1];
            foreach (var model in models.Take(models.Count - 1))
            {
                yield return new DiagnosticInfo(
                    Diagnostics.ServiceTypeDuplicated,
                    model.Location,
                    model.ServiceTypeFullName!.Replace("global::", string.Empty),
                    GetClassName(model.Namespace, model.ClassName),
                    GetClassName(registered.Namespace, registered.ClassName));
            }
        }
    }

    private static RegistryEntry CreateRegistryEntry(AccessorModel model)
    {
        var concreteName = String.IsNullOrEmpty(model.Namespace)
            ? $"global::{CSharpIdentifier.Escape(model.ClassName)}"
            : $"global::{model.Namespace}.{CSharpIdentifier.Escape(model.ClassName)}";
        return new RegistryEntry(
            model.Namespace,
            model.ServiceTypeFullName ?? concreteName,
            concreteName,
            model.RequiresConnectionFactory,
            model.ProviderName is not null,
            new EquatableArray<string>(model.Injects.Select(static x => x.TypeFullName)));
    }

    private static void EmitRegistry(SourceProductionContext context, ImmutableArray<RegistryEntry> registrations)
    {
        if (registrations.Length > 0)
        {
            var initializer = EmitRegistryInitializer(registrations);
            context.AddSource("DataAccessorRegistryInitializer.g.cs", SourceText.From(initializer, Encoding.UTF8));
        }
    }

    private sealed record RegistryEntry(
        string Namespace,
        string ServiceTypeName,
        string ConcreteTypeName,
        bool RequiresProvider,
        bool MultiProvider,
        EquatableArray<string> InjectTypeFqs);

    private static string EmitRegistryInitializer(ImmutableArray<RegistryEntry> entries)
    {
        using var builder = new SourceBuilder();
        builder.AutoGenerated();
        builder.EnableNullable();
        builder.Indent().Append("#pragma warning disable").NewLine();
        builder.NewLine();
        builder.Indent().Append("internal static class DataAccessorRegistryInitializer").NewLine();
        builder.BeginScope();
        builder.Indent().Append("[global::System.Runtime.CompilerServices.ModuleInitializer]").NewLine();
        builder.Indent().Append("internal static void Initialize()").NewLine();
        builder.BeginScope();
        foreach (var entry in entries)
        {
            var args = EnumerateDependencyTypes(entry)
                .Select(static x => $"({x})provider.GetService(typeof({x}))!")
                .ToList();
            builder.Indent()
                .Append("global::Smart.Data.Accessor.DataAccessorRegistry.Register<")
                .Append(entry.ServiceTypeName)
                .Append(">(static provider => new ")
                .Append(entry.ConcreteTypeName)
                .Append("(")
                .Append(String.Join(", ", args))
                .Append("));")
                .NewLine();
        }
        builder.EndScope();
        builder.EndScope();
        return builder.ToString();
    }

    private static IEnumerable<string> EnumerateDependencyTypes(RegistryEntry entry)
    {
        if (entry.RequiresProvider)
        {
            yield return entry.MultiProvider
                ? "global::Smart.Data.IDbProviderSelector"
                : "global::Smart.Data.IDbProvider";
        }
        foreach (var injectName in entry.InjectTypeFqs)
        {
            yield return injectName;
        }
    }

    private sealed record RegistrationSource(string HintName, string Source);

    private static (EquatableArray<RegistrationSource> Sources, EquatableArray<DiagnosticInfo> Diagnostics) BuildRegistrations(
        ImmutableArray<Result<RegistrationMethodModel>> methods,
        ImmutableArray<RegistryEntry> entries)
    {
        var sources = new List<RegistrationSource>();
        var diagnostics = new List<DiagnosticInfo>();

        // 診断を報告しつつ、実装可能な登録メソッドを出力先クラスごとにまとめる。
        // Report diagnostics and group implementable registration methods by output class.
        var groups = new List<(string Namespace, string ClassName, List<RegistrationMethodModel> Methods)>();
        foreach (var result in methods)
        {
            diagnostics.AddRange(result.Diagnostics);
            if (!result.HasValue)
            {
                continue;
            }

            var model = result.Value;

            var index = groups.FindIndex(x => (x.Namespace == model.Namespace) && (x.ClassName == model.ClassName));
            if (index < 0)
            {
                groups.Add((model.Namespace, model.ClassName, [model]));
            }
            else
            {
                groups[index].Methods.Add(model);
            }
        }

        // 出力を安定させ、生成ファイル名の衝突を診断する。
        // Stabilize output ordering and diagnose generated file-name collisions.
        var sorted = entries
            .OrderBy(static x => x.ConcreteTypeName, StringComparer.Ordinal)
            .ToList();

        var hintNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (ns, className, classMethods) in groups.OrderBy(static x => GetClassName(x.Namespace, x.ClassName), StringComparer.Ordinal))
        {
            var hintName = HintNameBuilder.BuildWithExtension(String.IsNullOrEmpty(ns) ? "global" : ns, ".Registration.g.cs", className);
            if (hintNames.TryGetValue(hintName, out var other))
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.HintNameCollision, classMethods[0].Location, GetClassName(ns, className), other));
                continue;
            }

            hintNames.Add(hintName, GetClassName(ns, className));
            sources.Add(new RegistrationSource(hintName, EmitRegistrationClass(diagnostics, ns, className, classMethods, sorted)));
        }

        return (new EquatableArray<RegistrationSource>(sources), new EquatableArray<DiagnosticInfo>(diagnostics));
    }

    private static string EmitRegistrationClass(
        List<DiagnosticInfo> diagnostics,
        string ns,
        string className,
        List<RegistrationMethodModel> methods,
        List<RegistryEntry> entries)
    {
        using var builder = new SourceBuilder();
        builder.AutoGenerated();
        builder.EnableNullable();
        builder.Indent().Append("#pragma warning disable").NewLine();
        builder.NewLine();

        if (!String.IsNullOrEmpty(ns))
        {
            builder.Namespace(ns);
            builder.NewLine();
        }

        builder.Indent().Append("partial class ").Append(CSharpIdentifier.Escape(className)).NewLine();
        builder.BeginScope();
        for (var i = 0; i < methods.Count; i++)
        {
            if (i > 0)
            {
                builder.NewLine();
            }
            EmitRegistrationMethod(diagnostics, builder, methods[i], entries);
        }
        builder.EndScope();
        return builder.ToString();
    }

    private static void EmitRegistrationMethod(
        List<DiagnosticInfo> diagnostics,
        SourceBuilder builder,
        RegistrationMethodModel method,
        IEnumerable<RegistryEntry> entries)
    {
        builder.Indent().Append(method.Signature).NewLine();
        builder.BeginScope();
        if (method.IsFallback)
        {
            builder.Indent().Append("throw new global::System.InvalidOperationException();").NewLine();
            builder.EndScope();
            return;
        }

        // SDA0602: Generate registrations for matching namespaces and diagnose an empty selection.
        // SDA0602: 名前空間に合うアクセサの登録を生成し、対象がなければ診断する。
        var targets = entries.Where(x => IsRegistrationTarget(method, x)).ToList();
        if (targets.Count == 0)
        {
            diagnostics.Add(new DiagnosticInfo(Diagnostics.RegistrationNoTarget, method.Location, method.MethodName));
        }

        foreach (var entry in targets)
        {
            var args = EnumerateDependencyTypes(entry)
                .Select(static x => $"global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<{x}>(__provider)")
                .ToList();
            builder.Indent()
                .Append("global::Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<")
                .Append(entry.ServiceTypeName)
                .Append(">(")
                .Append(method.ServicesExpression)
                .Append(", static __provider => new ")
                .Append(entry.ConcreteTypeName)
                .Append("(")
                .Append(String.Join(", ", args))
                .Append("));")
                .NewLine();
        }
        builder.Indent().Append("return ").Append(method.ServicesExpression).Append(";").NewLine();
        builder.EndScope();
    }

    private static bool IsRegistrationTarget(RegistrationMethodModel method, RegistryEntry entry)
    {
        if (method.RegisterAll)
        {
            return true;
        }

        foreach (var filter in method.NamespaceFilters)
        {
            if ((entry.Namespace == filter) || entry.Namespace.StartsWith(filter + ".", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
