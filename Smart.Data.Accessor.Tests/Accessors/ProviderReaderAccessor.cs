namespace Smart.Data.Accessor.Tests.Accessors;

using System.Data.Common;

using Smart.Data.Accessor.Attributes;

[DataAccessor]
internal sealed partial class ProviderReaderAccessor
{
    [ExecuteReader]
    [Sql("SELECT Id, Name, Type, Kind FROM Data")]
    public partial DbDataReader ReadAll();

    [ExecuteReader]
    [Sql("SELECT Id, Name, Type, Kind FROM Data")]
    public partial Task<DbDataReader> ReadAllAsync(CancellationToken cancel = default);
}
