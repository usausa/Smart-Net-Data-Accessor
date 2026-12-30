namespace Smart.Data.Accessor.Shared.Builders;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Smart.Data.Accessor.Shared.Helpers;

using SourceGenerateHelper;

// プロバイダー共通のアクセサ宣言を走査・検証し、クエリビルダー生成に必要な設定と対象メソッドを提供する。
// Scans and validates accessor declarations shared by provider generators, supplying settings and query builder methods.
internal static class ClassScanner
{
    public const string DataAccessorAttributeName = "Smart.Data.Accessor.Attributes.DataAccessorAttribute";

    private const string BindPrefixAttributeName = "Smart.Data.Accessor.Attributes.BindPrefixAttribute";

    public const string TrackingName = "BuilderClassModel";

    public static ClassScan ResolveClass(GeneratorAttributeSyntaxContext context)
    {
        var container = (INamedTypeSymbol)context.TargetSymbol;
        var ns = container.ContainingNamespace.IsGlobalNamespace ? string.Empty : container.ContainingNamespace.ToDisplayString();
        var accessibility = container.DeclaredAccessibility;
        var isPartial = (context.TargetNode is ClassDeclarationSyntax classSyntax) && classSyntax.Modifiers.Any(static x => x.Text == "partial");

        var profile = MappingAttributeHelper.ResolveProfile(container);
        var typeMaps = MappingAttributeHelper.BuildTypeMapLookup(container, profile);

        char? assemblyMarker = null;
        NamingConvention? assemblyNaming = null;
        string? assemblySchema = null;
        if (container.ContainingAssembly is { } assembly)
        {
            var assemblyAttributes = assembly.GetAttributes();
            assemblyMarker = ResolveBindMarker(assemblyAttributes);
            assemblyNaming = NamingAttributeHelper.Resolve(assemblyAttributes);
            assemblySchema = SchemaAttributeHelper.Resolve(assemblyAttributes);
        }
        var classAttributes = container.GetAttributes();
        var classMarker = ResolveBindMarker(classAttributes);
        var classNaming = NamingAttributeHelper.Resolve(classAttributes);
        var classSchema = SchemaAttributeHelper.Resolve(classAttributes);

        return new ClassScan(container, ns, container.Name, accessibility, isPartial, typeMaps, profile, assemblyMarker, classMarker, assemblyNaming, classNaming, assemblySchema, classSchema);
    }

    public static IEnumerable<(MatchedMethod Method, TPayload Payload)> EnumerateMethods<TPayload>(
        ClassScan scan,
        IReadOnlyList<(string Attribute, TPayload Payload)> targets,
        List<DiagnosticInfo> diagnostics)
    {
        // 対象属性を持つメソッドを見つけ、生成可能な宣言だけをプロバイダー固有の処理に渡す。
        // Find methods with target attributes and pass only valid declarations to provider-specific processing.
        foreach (var member in scan.Container.GetMembers())
        {
            if (member is not IMethodSymbol method)
            {
                continue;
            }

            var matchCount = 0;
            AttributeData? matchedAttribute = null;
            TPayload? payload = default;
            foreach (var attribute in method.GetAttributes())
            {
                var attributeName = attribute.AttributeClass?.ToDisplayString();
                foreach (var target in targets)
                {
                    if (target.Attribute == attributeName)
                    {
                        matchCount++;
                        matchedAttribute = attribute;
                        payload = target.Payload;
                        break;
                    }
                }
            }

            if (matchCount == 0)
            {
                continue;
            }

            var location = method.Locations.FirstOrDefault() is { } methodLocation ? LocationInfo.CreateFrom(methodLocation) : null;

            // SDA1001: A helper cannot be generated in a non-partial class.
            // SDA1001: partial でないクラスにはヘルパーを生成できない。
            if (!scan.IsPartial)
            {
                diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.InvalidContainer, location, scan.ClassName));
                continue;
            }

            // SDA1002: A method cannot have multiple query builder attributes.
            // SDA1002: 同じメソッドに複数のクエリビルダー属性は指定できない。
            if (matchCount > 1)
            {
                diagnostics.Add(new DiagnosticInfo(BuilderDiagnostics.QueryBuilderDuplicated, location, method.Name));
                continue;
            }

            // メソッドの指定をクラス・アセンブリの既定値より優先する。
            // Prefer method settings over class and assembly defaults.
            var methodAttributes = method.GetAttributes();
            var bindMarker = ResolveBindMarker(methodAttributes) ?? scan.ClassMarker ?? scan.AssemblyMarker ?? '@';
            var naming = NamingAttributeHelper.Resolve(methodAttributes) ?? scan.ClassNaming ?? scan.AssemblyNaming ?? NamingConvention.None;

            yield return (new MatchedMethod(method, matchedAttribute!, bindMarker, naming, location), payload!);
        }
    }

    private static char? ResolveBindMarker(ImmutableArray<AttributeData> attributes)
    {
        foreach (var attribute in attributes)
        {
            if ((attribute.AttributeClass?.ToDisplayString() == BindPrefixAttributeName) &&
                (attribute.ConstructorArguments.Length > 0) &&
                (attribute.ConstructorArguments[0].Value is char marker))
            {
                return marker;
            }
        }
        return null;
    }
}
