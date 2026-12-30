namespace Smart.Data.Accessor.Builders.SqlServer.Generator.Models;

using Smart.Data.Accessor.Shared.Builders;

using SourceGenerateHelper;

// SELECT COUNT(*) FROM <table>.
internal sealed record SqlServerCountModel(
    string MethodName,
    TableBinding Table,
    EquatableArray<ParameterBinding> ValueParams)
    : SqlServerMethodModel(MethodName, Table, ValueParams);
