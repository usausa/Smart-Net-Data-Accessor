namespace Smart.Data.Accessor.Generator.Models;

using Smart.Data.Accessor.Shared.Helpers;

internal sealed record OutputBinding(
    string ParameterName,
    string HandleName,
    // settable C# location to write the OUT/InputOutput value back to. Null → the out/ref-argument
    // path (EmitOutputWriteback looks up the parameter by ParameterName). Non-null (e.g. "args.Count")
    // for POCO-argument properties; WritebackTypeFullName gives the read type.
    string? WritebackTarget = null,
    string? WritebackTypeFullName = null,
    ConverterInfo? Converter = null);
