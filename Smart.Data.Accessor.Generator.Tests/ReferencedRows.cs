namespace Smart.Data.Accessor.Generator.Tests;

using Smart.Data.Accessor.Attributes;

public sealed record ReferencedPositionalRow([property: Name("ID_")] long Id, [property: Ignore] string? Temp)
{
    public string? Name { get; set; }
}

public sealed record ReferencedSeveralConstructorsRow(long Id, string? Name)
{
    public ReferencedSeveralConstructorsRow(long id)
        : this(id, null)
    {
    }
}

public sealed record ReferencedNoPositionalRow
{
    public long Id { get; set; }
}

public record struct ReferencedStructRow(long Id, string? Name);
