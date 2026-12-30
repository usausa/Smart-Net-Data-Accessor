namespace Smart.Data.Accessor.Attributes;

using System.Diagnostics.CodeAnalysis;

[ExcludeFromCodeCoverage]
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SchemaAttribute : Attribute
{
    public string Name { get; }

    public SchemaAttribute(string name)
    {
        Name = name;
    }
}
