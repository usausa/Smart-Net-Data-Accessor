namespace Smart.Data.Accessor.Tests;

using Smart.Data.Accessor.Scripts;

public sealed class ScriptHelperTests
{
    [Fact]
    public void IsNullReturnsTrueOnlyForNull()
    {
        Assert.True(ScriptHelper.IsNull(null));
        Assert.False(ScriptHelper.IsNull(string.Empty));
    }

    [Fact]
    public void IsNotNullReturnsFalseOnlyForNull()
    {
        Assert.False(ScriptHelper.IsNotNull(null));
        Assert.True(ScriptHelper.IsNotNull(string.Empty));
    }

    [Fact]
    public void IsEmptyReturnsTrueForNullOrEmpty()
    {
        Assert.True(ScriptHelper.IsEmpty(null));
        Assert.True(ScriptHelper.IsEmpty(string.Empty));
        Assert.False(ScriptHelper.IsEmpty("x"));
    }

    [Fact]
    public void IsNotEmptyReturnsFalseForNullOrEmpty()
    {
        Assert.False(ScriptHelper.IsNotEmpty(null));
        Assert.False(ScriptHelper.IsNotEmpty(string.Empty));
        Assert.True(ScriptHelper.IsNotEmpty("x"));
    }

    [Fact]
    public void AnyOfArrayReturnsTrueOnlyWithElements()
    {
        Assert.False(ScriptHelper.Any((int[]?)null));
        Assert.False(ScriptHelper.Any(Array.Empty<int>()));
        Assert.True(ScriptHelper.Any(new int[1]));
    }

    [Fact]
    public void AnyOfCollectionReturnsTrueOnlyWithElements()
    {
        Assert.False(ScriptHelper.Any((List<int>?)null));
        Assert.False(ScriptHelper.Any(new List<int>()));
        Assert.True(ScriptHelper.Any(new List<int> { 1 }));
    }

    [Fact]
    public void AnyOfSetReturnsTrueOnlyWithElements()
    {
        Assert.False(ScriptHelper.Any((HashSet<int>?)null));
        Assert.False(ScriptHelper.Any(new HashSet<int>()));
        Assert.True(ScriptHelper.Any(new HashSet<int> { 1 }));
    }

    [Fact]
    public void AnyOfEnumerableReturnsTrueOnlyWithElements()
    {
        Assert.False(ScriptHelper.Any<int>(null));
        Assert.False(ScriptHelper.Any(Enumerable.Range(0, 3).Where(static x => x > 2)));
        Assert.True(ScriptHelper.Any(Enumerable.Range(0, 3).Where(static x => x > 1)));
    }
}
