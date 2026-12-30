namespace Smart.Data.Accessor.Builders.Postgres.Generator.Models;

using Smart.Data.Accessor.Shared.Builders;

using SourceGenerateHelper;

// TRUNCATE TABLE <table>.
internal sealed record PostgresTruncateModel(
    string MethodName,
    TableBinding Table,
    EquatableArray<ParameterBinding> ValueParams)
    : PostgresMethodModel(MethodName, Table, ValueParams);
