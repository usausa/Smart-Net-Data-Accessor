namespace Smart.Data.Accessor.Generator.Models;

using Smart.Data.Accessor.Shared.Helpers;

using SourceGenerateHelper;

internal sealed record MemberBinding(
    string Name,
    ValueBindingInfo Binding,
    ValueBindingInfo? ElementBinding,
    EquatableArray<DiagnosticInfo> Diagnostics);
