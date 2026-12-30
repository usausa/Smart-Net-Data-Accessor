namespace Smart.Data.Accessor.Tests;

using System.Data.Common;
using System.Reflection;

using Smart.Data.Accessor.Helpers;
using Smart.Data.Accessor.Tests.Mock;
using Smart.Mock.Data;

public sealed class WrappedReaderForwardTests
{
    [Fact]
    public void StreamsAreForwardedToInnerReader()
    {
        using var command = new MockDbCommand();
        using var inner = new ProviderSpecificDataReader();
        using var reader = new WrappedReader(command, inner);

        Assert.Same(inner.Stream, reader.GetStream(0));
        Assert.Same(inner.TextReader, reader.GetTextReader(0));
        Assert.Same(inner.Nested, reader.GetData(0));
    }

    [Fact]
    public void ProviderSpecificMembersAreForwardedToInnerReader()
    {
        using var command = new MockDbCommand();
        using var inner = new ProviderSpecificDataReader();
        using var reader = new WrappedReader(command, inner);

        var values = new object[1];

        Assert.Equal(typeof(ProviderSpecificDataReader), reader.GetProviderSpecificFieldType(0));
        Assert.Equal(7, reader.GetProviderSpecificValue(7));
        Assert.Equal(1, reader.GetProviderSpecificValues(values));
        Assert.Same(inner, values[0]);
    }

    [Fact]
    public void ColumnSchemaIsForwardedToInnerReader()
    {
        using var command = new MockDbCommand();
        using var inner = new ProviderSpecificDataReader();
        using var reader = new WrappedReader(command, inner);

        Assert.Same(inner.ColumnSchema, reader.GetColumnSchema());
    }

    [Fact]
    public async Task AsyncSchemaIsForwardedToInnerReader()
    {
        using var source = new CancellationTokenSource();
        await using var command = new MockDbCommand();
        await using var inner = new ProviderSpecificDataReader();
        await using var reader = new WrappedReader(command, inner);

        Assert.Same(inner.ColumnSchema, await reader.GetColumnSchemaAsync(source.Token));
        Assert.Equal(source.Token, inner.Token);

        Assert.Same(inner.SchemaTable, await reader.GetSchemaTableAsync(TestContext.Current.CancellationToken));
        Assert.Equal(TestContext.Current.CancellationToken, inner.Token);
    }

    [Fact]
    public void AllVirtualMembersAreOverridden()
    {
        var members = typeof(WrappedReader)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(static x => x.IsVirtual && !x.IsFinal && (x.DeclaringType == typeof(DbDataReader)))
            .Select(static x => x.Name);

        Assert.Empty(members);
    }
}
