namespace Smart.Data.Accessor.Tests;

using System.Data;

using Smart.Data.Accessor.Tests.Accessors;
using Smart.Data.Accessor.Tests.Mock;
using Smart.Mock.Data;

public sealed class ReaderConnectionDisposeTests
{
    [Fact]
    public void PatternBReaderDisposesConnectionWhenOpenFails()
    {
        var connectionDisposed = 0;
        var provider = new DelegateDbProvider(() =>
        {
            var con = new OpenFailDbConnection();
            con.Disposed += (_, _) => connectionDisposed++;
            return con;
        });

        var accessor = new ProviderReaderAccessor(provider);

        Assert.Throws<InvalidOperationException>(accessor.ReadAll);
        Assert.Equal(1, connectionDisposed);
    }

    [Fact]
    public async Task PatternBReaderAsyncDisposesConnectionWhenOpenFails()
    {
        var connectionDisposed = 0;
        var provider = new DelegateDbProvider(() =>
        {
            var con = new OpenFailDbConnection();
            con.Disposed += (_, _) => connectionDisposed++;
            return con;
        });

        var accessor = new ProviderReaderAccessor(provider);

        await Assert.ThrowsAsync<InvalidOperationException>(() => accessor.ReadAllAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, connectionDisposed);
    }

    [Fact]
    public void PatternBReaderDisposesCommandAndConnectionWhenExecuteFails()
    {
        var connectionDisposed = 0;
        var commandDisposed = 0;
        var provider = new DelegateDbProvider(() =>
        {
            var con = new MockDbConnection();
            con.Disposed += (_, _) => connectionDisposed++;
            con.SetupCommand(cmd => cmd.Disposed += (_, _) => commandDisposed++);
            return con;
        });

        var accessor = new ProviderReaderAccessor(provider);

        Assert.Throws<InvalidOperationException>(accessor.ReadAll);
        Assert.Equal(1, commandDisposed);
        Assert.Equal(1, connectionDisposed);
    }

    [Fact]
    public async Task PatternBReaderAsyncDisposesCommandAndConnectionWhenExecuteFails()
    {
        var connectionDisposed = 0;
        var commandDisposed = 0;
        var provider = new DelegateDbProvider(() =>
        {
            var con = new MockDbConnection();
            con.Disposed += (_, _) => connectionDisposed++;
            con.SetupCommand(cmd => cmd.Disposed += (_, _) => commandDisposed++);
            return con;
        });

        var accessor = new ProviderReaderAccessor(provider);

        await Assert.ThrowsAsync<InvalidOperationException>(() => accessor.ReadAllAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, commandDisposed);
        Assert.Equal(1, connectionDisposed);
    }

    [Fact]
    public void PatternAReaderKeepsOpenedConnectionWhenExecuteFails()
    {
        using var con = new MockDbConnection();

        var accessor = new ExecuteAccessor();

        Assert.Throws<InvalidOperationException>(() => accessor.ReadAll(con));
        Assert.Equal(ConnectionState.Open, con.State);
    }

    [Fact]
    public void PatternAExecuteKeepsOpenedConnection()
    {
        using var con = new MockDbConnection();
        con.SetupCommand(static cmd => cmd.SetupResult(1));

        var accessor = new ExecuteAccessor();
        accessor.InsertName(con, "Alice", 1);

        Assert.Equal(ConnectionState.Open, con.State);
    }
}
