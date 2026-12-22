namespace Smart.Data.Accessor.Generator.Models;

using SourceGenerateHelper;

internal sealed record ImplicitBinding(
    string Name,
    string? Member,
    EquatableArray<string> ParameterNames,
    LocationInfo? Location);
