namespace Smart.Data.Accessor.Tests.Accessors;

using Smart.Data.Accessor.Attributes;
using Smart.Data.Accessor.Tests.Models;

[DataAccessor]
internal sealed partial class ProviderAsyncAccessor
{
    [Execute]
    [Sql("DELETE FROM Data")]
    public partial Task<int> DeleteAllAsync(CancellationToken cancel = default);

    [Query]
    [Sql("SELECT Id, Name, Type, Kind FROM Data")]
    public partial Task<IReadOnlyList<DataEntity>> QueryAllAsync(CancellationToken cancel = default);

    [QueryFirstOrDefault]
    [Sql("SELECT Id, Name, Type, Kind FROM Data")]
    public partial Task<DataEntity?> QueryFirstAsync(CancellationToken cancel = default);
}
