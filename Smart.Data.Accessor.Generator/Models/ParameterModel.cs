namespace Smart.Data.Accessor.Generator.Models;

using Smart.Data.Accessor.Shared.Helpers;

using SourceGenerateHelper;

internal enum ParameterDirectionType
{
    Input,
    Output,
    InputOutput,
    ReturnValue
}

internal enum ParameterRefKind
{
    None,
    Out,
    Ref
}

internal sealed record ParameterModel(
    string Name,
    string ParamName,
    string TypeFullName,
    bool IsCancellationToken,
    bool IsDbConnection,
    bool IsDbTransaction,
    ParameterDirectionType Direction,
    ParameterRefKind RefKind,
    ValueBindingInfo Binding,
    ValueBindingInfo? ElementBinding = null,
    // non-null when this parameter is a POCO argument on a [Procedure]/[DirectSql] method.
    // Its public properties are expanded into DB parameters; the parameter itself is not bound. The
    // method signature still declares the POCO argument.
    EquatableArray<PocoBindProperty>? PocoProperties = null,
    // SDA0513: public member names of this parameter's type (incl. inherited), captured in the
    // transform so the SQL stage can validate dotted /*@ root.Prop */ references without symbols.
    EquatableArray<string> MemberNames = default,
    EquatableArray<string> ImplicitNames = default,
    EquatableArray<string> ImplicitPathNames = default,
    EquatableArray<string> ImplicitStaticMembers = default,
    EquatableArray<string> ImplicitHiddenNames = default,
    EquatableArray<string> ImplicitCaseNames = default,
    EquatableArray<MemberBinding> MemberBindings = default,
    // SDA0510: whether an IN clause can take the parameter, and the properties of its type it cannot take.
    bool IsCollection = false,
    EquatableArray<string> SingleValueNames = default);
