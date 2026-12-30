namespace Smart.Data.Accessor.Shared.Helpers;

using Microsoft.CodeAnalysis;

// エンティティのプロパティから、読み取りとクエリ生成に共通する列マッピング設定を取得する。
// Reads column-mapping settings from entity properties for result mapping and query generation.
internal static class ColumnAttributeHelper
{
    private const string NameAttributeName = "Smart.Data.Accessor.Attributes.NameAttribute";
    private const string IgnoreAttributeName = "Smart.Data.Accessor.Attributes.IgnoreAttribute";
    private const string KeyAttributeName = "Smart.Data.Accessor.Attributes.KeyAttribute";
    private const string DatabaseManagedAttributeName = "Smart.Data.Accessor.Attributes.DatabaseManagedAttribute";

    public static ColumnAttributeInfo Read(IPropertySymbol property, NamingConvention naming)
    {
        string? name = null;
        var isKey = false;
        var keyOrder = 0;
        var isDatabaseManaged = false;
        var isIgnored = false;
        foreach (var attribute in property.GetColumnAttributes())
        {
            switch (attribute.AttributeClass?.ToDisplayString())
            {
                case NameAttributeName when (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is string nameValue):
                    name = nameValue;
                    break;
                case KeyAttributeName:
                    isKey = true;
                    keyOrder = (attribute.ConstructorArguments.Length > 0) && (attribute.ConstructorArguments[0].Value is int order) ? order : 0;
                    break;
                case DatabaseManagedAttributeName:
                    isDatabaseManaged = true;
                    break;
                case IgnoreAttributeName:
                    isIgnored = true;
                    break;
            }
        }
        return new ColumnAttributeInfo(name ?? NameConverter.Convert(property.Name, naming), isKey, keyOrder, isDatabaseManaged, isIgnored);
    }
}

// プロパティに指定された列マッピングの解決結果。
// Resolved column-mapping settings for a property.
internal readonly record struct ColumnAttributeInfo(string ColumnName, bool IsKey, int KeyOrder, bool IsDatabaseManaged, bool IsIgnored);
