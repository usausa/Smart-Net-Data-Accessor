namespace Smart.Data.Accessor.AotTests;

using System.Data;
using System.Data.Common;

using Smart.Data.Accessor.Attributes;

// Single-source Pattern B accessor exercised through all three DI paths.
[DataAccessor]
internal sealed partial class AotAccessor
{
    [Query]
    public partial IReadOnlyList<AotData> QueryAll();

    // 閾値超え(ハッシュ switch 形)＋大小違い列名＋衝突バケット＋未マップ/無別名列を実 SQLite で通す。
    // Above the threshold (hash-switch form) with case-variant names, a collision bucket and unmapped /
    // unaliased columns, against real SQLite.
    [Query]
    public partial IReadOnlyList<AotWideData> QueryWide();

    [Query]
    [Sql("SELECT Kind, Day, At FROM Value WHERE Kind IN /*@ kinds */(1)")]
    public partial ValueTask<IReadOnlyList<AotValue>> QueryValueAsync(IReadOnlyList<int> kinds, CancellationToken cancel);

    [ExecuteReader]
    [ReaderBehavior(CommandBehavior.SequentialAccess)]
    [Sql("SELECT Id, Body FROM Value")]
    public partial ValueTask<DbDataReader> ReadValueAsync(CancellationToken cancel);
}
