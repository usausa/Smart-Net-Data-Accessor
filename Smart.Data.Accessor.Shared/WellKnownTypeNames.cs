namespace Smart.Data.Accessor.Shared;

// アクセサとクエリビルダーの型判定で使う、フレームワーク型の表示名をまとめる。
// Collects framework type display names used to classify accessor and query builder symbols.
internal static class WellKnownTypeNames
{
    public const string CancellationToken = "System.Threading.CancellationToken";
    public const string EnumeratorCancellationAttribute = "System.Runtime.CompilerServices.EnumeratorCancellationAttribute";

    public const string Task = "System.Threading.Tasks.Task";
    public const string ValueTask = "System.Threading.Tasks.ValueTask";
    // Roslyn の型引数名はシンボルの取得方法によって T または TResult になる。
    // Roslyn may display the type parameter as T or TResult depending on how the symbol is obtained.
    public const string TaskOfT = "System.Threading.Tasks.Task<T>";
    public const string TaskOfTResult = "System.Threading.Tasks.Task<TResult>";
    public const string ValueTaskOfT = "System.Threading.Tasks.ValueTask<T>";
    public const string ValueTaskOfTResult = "System.Threading.Tasks.ValueTask<TResult>";

    public const string AsyncEnumerableOfT = "System.Collections.Generic.IAsyncEnumerable<T>";
    public const string ListOfT = "System.Collections.Generic.List<T>";

    public const string MemoryOfT = "System.Memory<T>";
    public const string ReadOnlyMemoryOfT = "System.ReadOnlyMemory<T>";
    public const string ImmutableArrayOfT = "System.Collections.Immutable.ImmutableArray<T>";
    public const string HashSetOfT = "System.Collections.Generic.HashSet<T>";
    public const string TuplePrefix = "System.Tuple<";
    public const string ValueTuplePrefix = "System.ValueTuple<";

    public const string DbConnection = "System.Data.Common.DbConnection";
    public const string DbTransaction = "System.Data.Common.DbTransaction";
    public const string DbDataReader = "System.Data.Common.DbDataReader";
    public const string DataReader = "System.Data.IDataReader";

    public const string Guid = "System.Guid";
    public const string DateTimeOffset = "System.DateTimeOffset";
    public const string TimeSpan = "System.TimeSpan";
}
