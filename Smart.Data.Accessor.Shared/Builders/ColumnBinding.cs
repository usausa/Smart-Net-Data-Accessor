namespace Smart.Data.Accessor.Shared.Builders;

using Smart.Data.Accessor.Shared.Helpers;

// エンティティ列から SQL パラメータへの束縛に必要な設定を保持する。
// Holds settings needed to bind an entity column to a SQL parameter.
internal sealed record ColumnBinding(
    string ColumnName,
    string PropertyName,
    ValueBindingInfo Binding,
    ColumnFlags Flags);

// 列のオプションフラグ(DB 側の構造情報)。WHERE / INSERT の組み立てに使う。
// Column option flags (DB-side structural info) used to shape WHERE / INSERT.
[Flags]
internal enum ColumnFlags
{
    None = 0,
    Key = 1,
    DatabaseManaged = 2
}

internal static class ColumnFlagsExtensions
{
    public static bool IsKey(this ColumnFlags flags) => (flags & ColumnFlags.Key) != 0;

    public static bool IsDatabaseManaged(this ColumnFlags flags) => (flags & ColumnFlags.DatabaseManaged) != 0;
}
