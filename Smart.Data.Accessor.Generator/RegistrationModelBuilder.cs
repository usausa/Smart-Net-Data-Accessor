namespace Smart.Data.Accessor.Generator;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Smart.Data.Accessor.Generator.Models;

using SourceGenerateHelper;

// アクセサ登録用 partial メソッドの宣言を検証し、登録対象と実装に必要な情報をモデル化する。
// Validates partial accessor-registration declarations and models their targets and implementation details.
internal static class RegistrationModelBuilder
{
    internal const string DataAccessorRegistrationAttributeName = "Smart.Data.Accessor.Attributes.DataAccessorRegistrationAttribute";
    private const string ServiceCollectionName = "global::Microsoft.Extensions.DependencyInjection.IServiceCollection";

    internal static Result<RegistrationMethodModel> BuildMethodResult(GeneratorAttributeSyntaxContext context)
    {
        var diagnostics = new List<DiagnosticInfo>();
        var syntax = (MethodDeclarationSyntax)context.TargetNode;
        if (context.TargetSymbol is not IMethodSymbol symbol)
        {
            return new Result<RegistrationMethodModel>(null!, new EquatableArray<DiagnosticInfo>(diagnostics));
        }

        var containingType = symbol.ContainingType;
        var containingNamespace = containingType.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : containingType.ContainingNamespace.ToDisplayString();
        if (!IsValidDefinition(symbol))
        {
            diagnostics.Add(new DiagnosticInfo(Diagnostics.InvalidRegistrationMethod, syntax.Identifier.GetLocation(), symbol.Name));

            var fallback = symbol.IsPartialDefinition && (symbol.PartialImplementationPart is null) &&
                           (containingType.ContainingType is null) && !containingType.IsFileLocal && !containingType.IsGenericType
                               ? new RegistrationMethodModel(
                                   containingNamespace,
                                   containingType.Name,
                                   symbol.Name,
                                   symbol.GetImplementationSignature(syntax),
                                   string.Empty,
                                   false,
                                   new EquatableArray<string>([]),
                                   LocationInfo.CreateFrom(syntax.Identifier.GetLocation()),
                                   IsFallback: true)
                               : null;
            return new Result<RegistrationMethodModel>(fallback!, new EquatableArray<DiagnosticInfo>(diagnostics));
        }

        // 登録対象は指定された名前空間の和集合とし、未指定があれば全件とする。
        // Register the union of specified namespaces, or all accessors if any namespace is unspecified.
        var registerAll = false;
        var filters = new List<string>();
        foreach (var attribute in context.Attributes)
        {
            string? ns = null;
            foreach (var argument in attribute.NamedArguments)
            {
                if ((argument.Key == "Namespace") && (argument.Value.Value is string value))
                {
                    ns = value;
                }
            }

            if (String.IsNullOrEmpty(ns))
            {
                registerAll = true;
            }
            else if (!filters.Contains(ns!))
            {
                filters.Add(ns!);
            }
        }

        var model = new RegistrationMethodModel(
            containingNamespace,
            containingType.Name,
            symbol.Name,
            symbol.GetImplementationSignature(syntax),
            CSharpIdentifier.Escape(symbol.Parameters[0].Name) + (symbol.Parameters[0].NullableAnnotation == NullableAnnotation.Annotated ? "!" : string.Empty),
            registerAll,
            new EquatableArray<string>(filters),
            LocationInfo.CreateFrom(syntax.Identifier.GetLocation()));
        return new Result<RegistrationMethodModel>(model, new EquatableArray<DiagnosticInfo>(diagnostics));
    }

    private static bool IsValidDefinition(IMethodSymbol symbol) =>
        symbol.IsStatic &&
        symbol.IsPartialDefinition &&
        (symbol.PartialImplementationPart is null) &&
        symbol.IsExtensionMethod &&
        !symbol.IsGenericMethod &&
        (symbol.Parameters.Length == 1) &&
        (symbol.Parameters[0].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == ServiceCollectionName) &&
        (symbol.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == ServiceCollectionName) &&
        (symbol.ContainingType.ContainingType is null) &&
        !symbol.ContainingType.IsFileLocal;
}
