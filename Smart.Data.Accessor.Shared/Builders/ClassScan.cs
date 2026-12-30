namespace Smart.Data.Accessor.Shared.Builders;

using Microsoft.CodeAnalysis;

using Smart.Data.Accessor.Shared.Helpers;

using SourceGenerateHelper;

// アクセサクラスの走査結果と、メソッドの解決に共通する設定を保持する。
// Holds accessor class scan results and shared settings for method resolution.
internal readonly record struct ClassScan(
    INamedTypeSymbol Container,
    string Namespace,
    string ClassName,
    Accessibility Accessibility,
    bool IsPartial,
    Dictionary<string, TypeMapInfo> TypeMaps,
    INamedTypeSymbol? Profile,
    char? AssemblyMarker,
    char? ClassMarker,
    NamingConvention? AssemblyNaming,
    NamingConvention? ClassNaming,
    string? AssemblySchema,
    string? ClassSchema);

// 対象メソッドと、そのスコープまで解決済みの生成設定を保持する。
// Holds a target method and generation settings resolved through its scope.
internal readonly record struct MatchedMethod(
    IMethodSymbol Method,
    AttributeData Attribute,
    char BindMarker,
    NamingConvention Naming,
    LocationInfo? Location);
