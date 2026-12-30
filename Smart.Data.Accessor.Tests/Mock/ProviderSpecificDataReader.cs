namespace Smart.Data.Accessor.Tests.Mock;

using System.Collections;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;

internal sealed class ProviderSpecificDataReader : DbDataReader, IDbColumnSchemaGenerator
{
    public MemoryStream Stream { get; } = new();

    public StringReader TextReader { get; } = new(string.Empty);

    public DbDataReader Nested { get; } = MockData.EmptyDataReader();

    public DataTable SchemaTable { get; } = new();

    public ReadOnlyCollection<DbColumn> ColumnSchema { get; } = new([]);

    public CancellationToken Token { get; private set; }

    public override int Depth => 0;

    public override int FieldCount => 0;

    public override bool HasRows => false;

    public override bool IsClosed => false;

    public override int RecordsAffected => 0;

    public override object this[int ordinal] => throw new NotSupportedException();

    public override object this[string name] => throw new NotSupportedException();

    public override bool GetBoolean(int ordinal) => throw new NotSupportedException();

    public override byte GetByte(int ordinal) => throw new NotSupportedException();

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

    public override char GetChar(int ordinal) => throw new NotSupportedException();

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

    public override string GetDataTypeName(int ordinal) => throw new NotSupportedException();

    public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();

    public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

    public override double GetDouble(int ordinal) => throw new NotSupportedException();

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();

    public override Type GetFieldType(int ordinal) => throw new NotSupportedException();

    public override float GetFloat(int ordinal) => throw new NotSupportedException();

    public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

    public override short GetInt16(int ordinal) => throw new NotSupportedException();

    public override int GetInt32(int ordinal) => throw new NotSupportedException();

    public override long GetInt64(int ordinal) => throw new NotSupportedException();

    public override string GetName(int ordinal) => throw new NotSupportedException();

    public override int GetOrdinal(string name) => throw new NotSupportedException();

    public override string GetString(int ordinal) => throw new NotSupportedException();

    public override object GetValue(int ordinal) => throw new NotSupportedException();

    public override int GetValues(object[] values) => throw new NotSupportedException();

    public override bool IsDBNull(int ordinal) => throw new NotSupportedException();

    public override bool NextResult() => false;

    public override bool Read() => false;

    public override Stream GetStream(int ordinal) => Stream;

    public override TextReader GetTextReader(int ordinal) => TextReader;

    public override Type GetProviderSpecificFieldType(int ordinal) => typeof(ProviderSpecificDataReader);

    public override object GetProviderSpecificValue(int ordinal) => ordinal;

    public override int GetProviderSpecificValues(object[] values)
    {
        values[0] = this;
        return 1;
    }

    public ReadOnlyCollection<DbColumn> GetColumnSchema() => ColumnSchema;

    public override Task<ReadOnlyCollection<DbColumn>> GetColumnSchemaAsync(CancellationToken cancellationToken = default)
    {
        Token = cancellationToken;
        return Task.FromResult(ColumnSchema);
    }

    public override Task<DataTable?> GetSchemaTableAsync(CancellationToken cancellationToken = default)
    {
        Token = cancellationToken;
        return Task.FromResult<DataTable?>(SchemaTable);
    }

    protected override DbDataReader GetDbDataReader(int ordinal) => Nested;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Stream.Dispose();
            TextReader.Dispose();
            Nested.Dispose();
            SchemaTable.Dispose();
        }

        base.Dispose(disposing);
    }
}
