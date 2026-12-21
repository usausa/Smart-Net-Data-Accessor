namespace Smart.Data.Accessor.Tests.Mock;

using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

internal sealed class DisposeLogDbConnection : DbConnection
{
    private readonly List<string> log;

    private ConnectionState state;

    private bool disposingAsync;

    public DisposeLogDbConnection(List<string> log)
    {
        this.log = log;
    }

    [AllowNull]
    public override string ConnectionString { get; set; } = string.Empty;

    public override string Database => string.Empty;

    public override string DataSource => string.Empty;

    public override string ServerVersion => string.Empty;

    public override ConnectionState State => state;

    public override void Open()
    {
        state = ConnectionState.Open;
    }

    public override void Close()
    {
        state = ConnectionState.Closed;
    }

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

    protected override DbCommand CreateDbCommand() => new DisposeLogDbCommand(log);

    public override ValueTask DisposeAsync()
    {
        log.Add("connection.DisposeAsync");
        disposingAsync = true;
        return base.DisposeAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposingAsync)
        {
            log.Add("connection.Dispose");
        }
        base.Dispose(disposing);
    }
}
