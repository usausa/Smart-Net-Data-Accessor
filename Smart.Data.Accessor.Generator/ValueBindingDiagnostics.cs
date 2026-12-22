namespace Smart.Data.Accessor.Generator;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

using Smart.Data.Accessor.Shared.Helpers;

using SourceGenerateHelper;

internal static class ValueBindingDiagnostics
{
    public static void Report(List<DiagnosticInfo> diagnostics, List<ValueBindingProblem> problems, IMethodSymbol method, string memberName, Location? memberLocation)
    {
        var methodLocation = method.Locations.FirstOrDefault();
        foreach (var problem in problems)
        {
            diagnostics.Add(problem.Kind switch
            {
                ValueBindingProblemKind.UndefinedDbType => new DiagnosticInfo(
                    Diagnostics.UndefinedEnumValue,
                    problem.Attribute?.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? memberLocation,
                    "DbType",
                    problem.Text),
                ValueBindingProblemKind.DbTypeConflict => new DiagnosticInfo(Diagnostics.DbTypeAttributeConflict, memberLocation, method.Name, memberName),
                ValueBindingProblemKind.ProviderDbTypeNotSupported => new DiagnosticInfo(Diagnostics.DbTypeProviderEnumNotWhitelisted, memberLocation, method.Name, memberName, problem.Text),
                ValueBindingProblemKind.ConverterNotIValueConverter => new DiagnosticInfo(Diagnostics.ConverterNotIValueConverter, methodLocation, method.Name, problem.Text),
                ValueBindingProblemKind.ConverterClrTypeMismatch => new DiagnosticInfo(Diagnostics.ConverterTClrMismatch, methodLocation, method.Name, memberName),
                ValueBindingProblemKind.ConverterMethodsMissing => new DiagnosticInfo(Diagnostics.ConverterStaticAbstractMissing, methodLocation, method.Name, problem.Text),
                _ => new DiagnosticInfo(Diagnostics.TypeHandlerDuplicated, methodLocation, method.Name, memberName)
            });
        }
    }

    public static ConverterResolution? ResolveConverter(
        List<DiagnosticInfo> diagnostics,
        IMethodSymbol method,
        string memberName,
        ImmutableArray<AttributeData> attributes,
        ITypeSymbol valueType,
        INamedTypeSymbol container,
        INamedTypeSymbol? profile)
    {
        var problems = new List<ValueBindingProblem>();
        var converter = ValueBindingResolver.ResolveConverter(valueType, attributes, method, container, profile, problems);
        Report(diagnostics, problems, method, memberName, null);
        return converter;
    }
}
