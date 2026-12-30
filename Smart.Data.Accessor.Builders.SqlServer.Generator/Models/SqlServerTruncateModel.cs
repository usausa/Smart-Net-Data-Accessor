namespace Smart.Data.Accessor.Builders.SqlServer.Generator.Models;

using Smart.Data.Accessor.Shared.Builders;

using SourceGenerateHelper;

// TRUNCATE TABLE <table>.
internal sealed record SqlServerTruncateModel(
    string MethodName,
    TableBinding Table,
    EquatableArray<ParameterBinding> ValueParams)
    : SqlServerMethodModel(MethodName, Table, ValueParams);
