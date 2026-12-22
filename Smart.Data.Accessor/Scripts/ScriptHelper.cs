namespace Smart.Data.Accessor.Scripts;

using System.Runtime.CompilerServices;

public static class ScriptHelper
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNull(object? value) => value is null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNotNull(object? value) => value is not null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsEmpty(string? value) => String.IsNullOrEmpty(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNotEmpty(string? value) => !String.IsNullOrEmpty(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Any<T>(IEnumerable<T>? values) => (values is not null) && values.Any();
}
