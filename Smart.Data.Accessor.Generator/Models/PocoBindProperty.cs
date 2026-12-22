namespace Smart.Data.Accessor.Generator.Models;

using Smart.Data.Accessor.Shared.Helpers;

// a property of a POCO procedure/DirectSql argument, expanded into one DB parameter.
// Input by default; [Direction(Output/InputOutput)] makes it an output written back to
// {ArgName}.{PropertyName}. The value is read from {ArgName}.{PropertyName}.
internal sealed record PocoBindProperty(
    string PropertyName,
    string ParamName,                  // DB parameter name (BindMarker is prepended at emit): [Name] or PropertyName
    string TypeFullName,
    ParameterDirectionType Direction,
    ValueBindingInfo Binding,
    string HandleName);                // __op_{ArgName}_{PropertyName} for Output / InputOutput
