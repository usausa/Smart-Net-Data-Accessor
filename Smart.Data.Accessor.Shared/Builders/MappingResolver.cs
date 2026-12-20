namespace Smart.Data.Accessor.Shared.Builders;

using Microsoft.CodeAnalysis;

using Smart.Data.Accessor.Shared.Helpers;

// クエリビルダーの列に適用する型ハンドラーを、メンバーからプロファイルまでの優先順位で解決する。
// Resolves column type handlers for query builders in member-to-profile precedence order.
internal static class MappingResolver
{
    public static INamedTypeSymbol? ResolveTypeHandler(
        IPropertySymbol property,
        IMethodSymbol method,
        INamedTypeSymbol container,
        INamedTypeSymbol? profile)
    {
        // 明示されたメンバー設定を優先し、指定がない場合だけ外側のスコープを型で検索する。
        // Prefer an explicit member setting; search outer scopes by type only when none is specified.
        foreach (var attribute in property.GetAttributes())
        {
            if (ConverterScopeHelper.TryGetHandlerConverter(attribute, out var memberConverter))
            {
                return memberConverter;
            }
        }

        return ConverterScopeHelper.FindTypeKeyedConverter(method.GetAttributes(), property.Type)
            ?? ConverterScopeHelper.FindTypeKeyedConverter(container.GetAttributes(), property.Type)
            ?? (profile is null ? null : ConverterScopeHelper.FindTypeKeyedConverter(profile.GetAttributes(), property.Type));
    }
}
