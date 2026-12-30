namespace Smart.Data.Accessor.Shared.Builders;

using Smart.Data.Accessor.Shared.Helpers;

internal sealed record ConditionBinding(
    string ColumnName,
    string Name,
    string ValueExpression,
    ValueBindingInfo Binding);
