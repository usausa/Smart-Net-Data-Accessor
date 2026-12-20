namespace Smart.Data.Accessor.Generator;

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

using Smart.Data.Accessor.Shared.Helpers;

using SourceGenerateHelper;

// 型ハンドラーをメンバーからプロファイルまでの優先順位で解決し、
// アクセサの読み書きに利用できる変換器か検証して診断と束縛情報を返す。
// Resolves type handlers in member-to-profile precedence order, validates them for
// accessor reads and writes, and returns binding information and diagnostics.
internal static class ConverterResolver
{
    internal sealed record ConverterResolution(string ConverterTypeFullName, ITypeSymbol DbType, ITypeSymbol ClrType);

    internal readonly record struct Scope(IMethodSymbol Method, INamedTypeSymbol AccessorClass, INamedTypeSymbol? Profile);

    public static ConverterResolution? Resolve(
        List<DiagnosticInfo> diagnostics,
        IMethodSymbol method,
        string memberName,
        ImmutableArray<AttributeData> memberAttributes,
        ITypeSymbol valueType,
        in Scope scope)
    {
        // メンバーへの明示指定を優先し、重複や対象型との不一致を診断する。
        // Prefer explicit member bindings and diagnose duplicates or incompatible value types.
        var memberConverters = ConverterScopeHelper.CollectHandlerConverters(memberAttributes);
        if (memberConverters.Count > 0)
        {
            // SDA0309: More than one handler is specified on the same member.
            if (memberConverters.Count > 1)
            {
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.TypeHandlerDuplicated,
                    method.Locations.FirstOrDefault(),
                    method.Name,
                    memberName));
            }

            return memberConverters[0] is { } explicitConverter
                ? Validate(diagnostics, method, memberName, explicitConverter, valueType, requireClrMatch: true)
                : null;
        }

        // 明示指定がなければ、メソッド、クラス、プロファイルの順に対象型に合う変換器を探す。
        // Otherwise search the method, class, and profile, in order, for a matching converter.
        foreach (var owner in EnumerateScopeOwners(scope))
        {
            if (ConverterScopeHelper.FindTypeKeyedConverter(owner.GetAttributes(), valueType) is { } scopedConverter)
            {
                return Validate(diagnostics, method, memberName, scopedConverter, valueType, requireClrMatch: false);
            }
        }

        return null;
    }

    private static IEnumerable<ISymbol> EnumerateScopeOwners(Scope scope)
    {
        yield return scope.Method;
        yield return scope.AccessorClass;
        if (scope.Profile is not null)
        {
            yield return scope.Profile;
        }
    }

    private static ConverterResolution? Validate(
        List<DiagnosticInfo> diagnostics,
        IMethodSymbol method,
        string memberName,
        INamedTypeSymbol converter,
        ITypeSymbol valueType,
        bool requireClrMatch)
    {
        // 生成コードから型と変換メソッドを利用できることを確認し、不正な指定は診断する。
        // Verify that generated code can use the converter type and methods, reporting invalid bindings.
        // SDA0304: The converter must implement IValueConverter<TDb, TClr>.
        if (!ConverterScopeHelper.TryGetConverterTypes(converter, out var dbType, out var clrType))
        {
            diagnostics.Add(new DiagnosticInfo(
                Diagnostics.ConverterNotIValueConverter,
                method.Locations.FirstOrDefault(),
                method.Name,
                converter.ToDisplayString()));
            return null;
        }

        // SDA0305: An explicitly bound converter must match the value type.
        if (!ConverterScopeHelper.ClrMatchesValueType(clrType, valueType))
        {
            if (requireClrMatch)
            {
                diagnostics.Add(new DiagnosticInfo(
                    Diagnostics.ConverterTClrMismatch,
                    method.Locations.FirstOrDefault(),
                    method.Name,
                    memberName));
            }
            return null;
        }

        // SDA0306: Generated code must be able to call both conversion methods.
        if (!ConverterScopeHelper.HasCallableConversionMethods(converter))
        {
            diagnostics.Add(new DiagnosticInfo(
                Diagnostics.ConverterStaticAbstractMissing,
                method.Locations.FirstOrDefault(),
                method.Name,
                converter.ToDisplayString()));
            return null;
        }

        return new ConverterResolution(converter.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), dbType, clrType);
    }
}
