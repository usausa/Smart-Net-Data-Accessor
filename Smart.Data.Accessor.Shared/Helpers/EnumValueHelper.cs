namespace Smart.Data.Accessor.Shared.Helpers;

using System.Globalization;

using Microsoft.CodeAnalysis;

internal static class EnumValueHelper
{
    public static string ToText(TypedConstant constant) =>
        Convert.ToInt64(constant.Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
}
