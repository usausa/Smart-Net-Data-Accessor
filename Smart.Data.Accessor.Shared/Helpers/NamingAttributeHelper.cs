namespace Smart.Data.Accessor.Shared.Helpers;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

// 各スコープに指定された命名規約を読み取り、未定義値を診断できるようにする。
// Reads naming conventions at each scope and identifies undefined values for diagnostics.
internal static class NamingAttributeHelper
{
    private const string NamingAttributeName = "Smart.Data.Accessor.Attributes.NamingAttribute";

    public static NamingConvention? Resolve(ImmutableArray<AttributeData> attributes)
    {
        foreach (var attribute in attributes)
        {
            if ((attribute.AttributeClass?.ToDisplayString() == NamingAttributeName) &&
                (attribute.ConstructorArguments.Length > 0) &&
                (attribute.ConstructorArguments[0].Value is int value))
            {
                return IsDefined(value) ? (NamingConvention)value : NamingConvention.None;
            }
        }
        return null;
    }

    public static AttributeData? FindInvalid(ImmutableArray<AttributeData> attributes, out int value)
    {
        foreach (var attribute in attributes)
        {
            if ((attribute.AttributeClass?.ToDisplayString() == NamingAttributeName) &&
                (attribute.ConstructorArguments.Length > 0) &&
                (attribute.ConstructorArguments[0].Value is int raw) &&
                !IsDefined(raw))
            {
                value = raw;
                return attribute;
            }
        }
        value = 0;
        return null;
    }

    private static bool IsDefined(int value) =>
        value is >= (int)NamingConvention.None and <= (int)NamingConvention.UpperCase;
}
