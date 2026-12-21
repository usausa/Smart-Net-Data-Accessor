namespace Smart.Data.Accessor.Tests.Mock;

using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Smart.Mock.Data;

internal sealed class DisposeLogDbCommand : DbCommand
{
    private readonly List<string> log;

    private bool disposingAsync;

    public DisposeLogDbCommand(List<string> log)
    {
        this.log = log;
    }

    [AllowNull]
    public override string CommandText { get; set; } = string.Empty;

    public override int CommandTimeout { get; set; }

    public override CommandType CommandType { get; set; }

    protected override DbConnection? DbConnection { get; set; }

    protected override DbParameterCollection DbParameterCollection { get; } = new MockDbParameterCollection();

    protected override DbTransaction? DbTransaction { get; set; }

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; }

    public override void Cancel()
    {
    }

    public override void Prepare()
    {
    }

    protected override DbParameter CreateDbParameter() => new MockDbParameter();

    public override int ExecuteNonQuery() => 1;

    public override object ExecuteScalar() => throw new NotSupportedException();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => new DisposeLogDataReader(log);

    public override ValueTask DisposeAsync()
    {
        log.Add("command.DisposeAsync");
        disposingAsync = true;
        return base.DisposeAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposingAsync)
        {
            log.Add("command.Dispose");
        }
        base.Dispose(disposing);
    }
}
