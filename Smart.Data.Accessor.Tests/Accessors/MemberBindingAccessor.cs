namespace Smart.Data.Accessor.Tests.Accessors;

using System.Data;
using System.Data.Common;

using Smart.Data.Accessor.Attributes;
using Smart.Data.Accessor.Tests.Models;

[DataAccessor]
internal sealed partial class MemberBindingAccessor
{
    [Execute]
    public partial int Insert(DbConnection con, TimestampEntity entity);

    [Execute]
    public partial int InsertImplicit(DbConnection con, TimestampEntity entity);
}

[DataAccessor]
[TypeHandler(typeof(TicksConverter))]
[TypeMap(typeof(string), DbType.AnsiString)]
internal sealed partial class ScopedMemberBindingAccessor
{
    [Execute]
    public partial int Insert(DbConnection con, PlainTimestampEntity entity);

    [Execute]
    public partial int InsertData(DbConnection con, DataEntity entity);
}
