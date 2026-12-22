namespace Smart.Data.Accessor.Tests.Accessors;

using System.Data.Common;

using Smart.Data.Accessor.Attributes;
using Smart.Data.Accessor.Tests.Models;

internal sealed class BuilderKeyEntity
{
    [Key(1)]
    [TypeHandler(typeof(TicksConverter))]
    public DateTime At { get; set; }

    [Key(2)]
    [AnsiString]
    [SqlSize(20)]
    public string Code { get; set; } = string.Empty;
}

[DataAccessor]
internal sealed partial class BuilderKeyAccessor
{
    [Delete(typeof(BuilderKeyEntity), Table = "Keys")]
    [Execute]
    public partial int Delete(DbConnection con, DateTime at, string code);

    [SelectSingle(typeof(BuilderKeyEntity), Table = "Keys")]
    [QueryFirstOrDefault]
    public partial BuilderKeyEntity? Get(DbConnection con, DateTime at, string code);
}
