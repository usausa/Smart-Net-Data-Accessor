namespace Smart.Data.Accessor.Shared.Helpers;

using Microsoft.CodeAnalysis;

internal sealed record ValueBindingInfo(
    string? DbTypeExpression,
    int? Size,
    string? EnumUnderlyingFullName,
    bool IsNullable,
    ProviderDbTypeInfo? Provider,
    ConverterInfo? Converter)
{
    public static ValueBindingInfo None { get; } = new(null, null, null, false, null, null);

    public bool IsEmpty => (DbTypeExpression is null) && (Size is null) && (EnumUnderlyingFullName is null) && (Provider is null) && (Converter is null);
}

internal sealed record ProviderDbTypeInfo(string ParameterTypeFullName, string PropertyName, string ValueExpression);

internal sealed record ConverterInfo(string TypeFullName, string DbTypeFullName, string ClrTypeFullName);

internal sealed record ConverterResolution(string ConverterTypeFullName, ITypeSymbol DbType, ITypeSymbol ClrType);

internal readonly record struct ValueBindingScope(
    IMethodSymbol Method,
    INamedTypeSymbol Container,
    INamedTypeSymbol? Profile,
    Dictionary<string, TypeMapInfo> TypeMaps);

internal enum ValueBindingProblemKind
{
    UndefinedDbType,
    DbTypeConflict,
    ProviderDbTypeNotSupported,
    ConverterNotIValueConverter,
    ConverterClrTypeMismatch,
    ConverterMethodsMissing,
    ConverterDuplicated
}

internal readonly record struct ValueBindingProblem(ValueBindingProblemKind Kind, string Text, AttributeData? Attribute = null);
