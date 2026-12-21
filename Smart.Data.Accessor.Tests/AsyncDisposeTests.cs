namespace Smart.Data.Accessor.Tests;

using Smart.Data.Accessor.Tests.Accessors;
using Smart.Data.Accessor.Tests.Mock;

public sealed class AsyncDisposeTests
{
    [Fact]
    public async Task PatternBExecuteAsyncDisposesCommandAndConnectionAsynchronously()
    {
        var log = new List<string>();
        var accessor = new ProviderAsyncAccessor(new DelegateDbProvider(() => new DisposeLogDbConnection(log)));

        await accessor.DeleteAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["command.DisposeAsync", "connection.DisposeAsync"], log);
    }

    [Fact]
    public async Task PatternBQueryListAsyncDisposesReaderCommandAndConnectionAsynchronously()
    {
        var log = new List<string>();
        var accessor = new ProviderAsyncAccessor(new DelegateDbProvider(() => new DisposeLogDbConnection(log)));

        await accessor.QueryAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["reader.DisposeAsync", "command.DisposeAsync", "connection.DisposeAsync"], log);
    }

    [Fact]
    public async Task PatternBQueryFirstAsyncDisposesReaderCommandAndConnectionAsynchronously()
    {
        var log = new List<string>();
        var accessor = new ProviderAsyncAccessor(new DelegateDbProvider(() => new DisposeLogDbConnection(log)));

        await accessor.QueryFirstAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["reader.DisposeAsync", "command.DisposeAsync", "connection.DisposeAsync"], log);
    }

    [Fact]
    public async Task PatternAExecuteAsyncDisposesCommandAsynchronouslyAndKeepsConnection()
    {
        var log = new List<string>();
        await using var con = new DisposeLogDbConnection(log);

        var accessor = new AsyncAccessor();
        await accessor.InsertAsync(con, "Alice", 1);

        Assert.Equal(["command.DisposeAsync"], log);
    }
}
