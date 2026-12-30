namespace Smart.Data.Accessor.Shared.Helpers;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

internal static class SchemaAttributeHelper
{
    private const string SchemaAttributeName = "Smart.Data.Accessor.Attributes.SchemaAttribute";

    public static string? Resolve(ImmutableArray<AttributeData> attributes)
    {
        foreach (var attribute in attributes)
        {
            if ((attribute.AttributeClass?.ToDisplayString() == SchemaAttributeName) &&
                (attribute.ConstructorArguments.Length > 0))
            {
                return attribute.ConstructorArguments[0].Value as string ?? string.Empty;
            }
        }
        return null;
    }
}
