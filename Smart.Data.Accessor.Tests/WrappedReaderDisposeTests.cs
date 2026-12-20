namespace Smart.Data.Accessor.Tests;

using System.Data;

using Smart.Data.Accessor.Tests.Accessors;
using Smart.Data.Accessor.Tests.Mock;
using Smart.Mock.Data;

public sealed class WrappedReaderDisposeTests
{
    [Fact]
    public void PatternBReaderDisposesCommandAndConnectionWhenReaderDisposeFails()
    {
        var connectionDisposed = 0;
        var commandDisposed = 0;
        var provider = new DelegateDbProvider(() =>
        {
            var con = new MockDbConnection();
            con.Disposed += (_, _) => connectionDisposed++;
            con.SetupCommand(cmd =>
            {
                cmd.Disposed += (_, _) => commandDisposed++;
                cmd.SetupResult(new CloseFailDataReader());
            });
            return con;
        });

        var accessor = new ProviderReaderAccessor(provider);
        var reader = accessor.ReadAll();

        Assert.Throws<InvalidOperationException>(reader.Dispose);
        Assert.Equal(1, commandDisposed);
        Assert.Equal(1, connectionDisposed);
    }

    [Fact]
    public async Task PatternBReaderDisposeAsyncDisposesCommandAndConnectionWhenReaderDisposeFails()
    {
        var connectionDisposed = 0;
        var commandDisposed = 0;
        var provider = new DelegateDbProvider(() =>
        {
            var con = new MockDbConnection();
            con.Disposed += (_, _) => connectionDisposed++;
            con.SetupCommand(cmd =>
            {
                cmd.Disposed += (_, _) => commandDisposed++;
                cmd.SetupResult(new CloseFailDataReader());
            });
            return con;
        });

        var accessor = new ProviderReaderAccessor(provider);
        var reader = await accessor.ReadAllAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await reader.DisposeAsync());
        Assert.Equal(1, commandDisposed);
        Assert.Equal(1, connectionDisposed);
    }

    [Fact]
    public void PatternBReaderDisposeDisposesCommandAndConnectionOnce()
    {
        var connectionDisposed = 0;
        var commandDisposed = 0;
        var provider = new DelegateDbProvider(() =>
        {
            var con = new MockDbConnection();
            con.Disposed += (_, _) => connectionDisposed++;
            con.SetupCommand(cmd =>
            {
                cmd.Disposed += (_, _) => commandDisposed++;
                cmd.SetupResult(MockData.EmptyDataReader());
            });
            return con;
        });

        var accessor = new ProviderReaderAccessor(provider);
        var reader = accessor.ReadAll();
        reader.Dispose();

        Assert.Equal(1, commandDisposed);
        Assert.Equal(1, connectionDisposed);
    }

    [Fact]
    public async Task PatternBReaderDisposeAsyncDisposesCommandAndConnectionOnce()
    {
        var connectionDisposed = 0;
        var commandDisposed = 0;
        var provider = new DelegateDbProvider(() =>
        {
            var con = new MockDbConnection();
            con.Disposed += (_, _) => connectionDisposed++;
            con.SetupCommand(cmd =>
            {
                cmd.Disposed += (_, _) => commandDisposed++;
                cmd.SetupResult(MockData.EmptyDataReader());
            });
            return con;
        });

        var accessor = new ProviderReaderAccessor(provider);
        var reader = await accessor.ReadAllAsync(TestContext.Current.CancellationToken);
        await reader.DisposeAsync();

        Assert.Equal(1, commandDisposed);
        Assert.Equal(1, connectionDisposed);
    }

    [Fact]
    public void PatternBReaderCloseKeepsCommandAndConnection()
    {
        var connectionDisposed = 0;
        var commandDisposed = 0;
        MockDbConnection? connection = null;
        var provider = new DelegateDbProvider(() =>
        {
            var con = new MockDbConnection();
            con.Disposed += (_, _) => connectionDisposed++;
            con.SetupCommand(cmd =>
            {
                cmd.Disposed += (_, _) => commandDisposed++;
                cmd.SetupResult(MockData.EmptyDataReader());
            });
            connection = con;
            return con;
        });

        var accessor = new ProviderReaderAccessor(provider);
        using var reader = accessor.ReadAll();
        reader.Close();

        Assert.True(reader.IsClosed);
        Assert.Equal(0, commandDisposed);
        Assert.Equal(0, connectionDisposed);
        Assert.NotNull(connection);
        Assert.Equal(ConnectionState.Open, connection.State);
    }
}
