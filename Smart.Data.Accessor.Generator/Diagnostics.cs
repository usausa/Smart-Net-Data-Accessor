namespace Smart.Data.Accessor.Generator;

using Microsoft.CodeAnalysis;

using SourceGenerateHelper;

// Core DataAccessor generator diagnostics. IDs follow a phase-based banding aligned with the pipeline:
//   SDA00xx  class-level        (BuildClassResult: class structure + class attributes [Inject]/[Provider]/[ExecuteConfig])
//   SDA01xx  method structure   (method partial / command-source exclusivity A-group・B-group / empty [Procedure] name・[Sql] text)
//   SDA02xx  parameter/direction(parameter attributes, [Direction], [DirectSql] param)
//   SDA03xx  return/mapping     (return-type shapes, reader, converter, [TypeHandler])
//   SDA04xx  SQL-file resolution(CompleteModel: SQL-file conflicts)
//   SDA05xx  2-way SQL parse    (BuildSqlEmitCode: tokenizer / pragma / parameter checks)
//   SDA06xx  DI registration    (RegistrationModelBuilder: [DataAccessorRegistration] method shape / targets)
// Builder generator diagnostics use the SDA1xxx band (see BuilderDiagnostics).
// 2026-12-31 に各帯域を処理の順で欠番なしに並べ直した(3.7.0 からの番号。AnalyzerReleases 台帳は不採用)。
// Each band was renumbered gap-free in processing order on 2026-12-31 (IDs as of 3.7.0; the AnalyzerReleases ledger is not used).
internal static class Diagnostics
{
    // ==================================================================
    // SDA00xx — class-level
    // ==================================================================

    public static DiagnosticDescriptor InvalidClass { get; } = new(
        id: "SDA0001",
        title: "Invalid DataAccessor class",
        messageFormat: "[DataAccessor] class must be partial. class=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor DataAccessorClassKind { get; } = new(
        id: "SDA0002",
        title: "Unsupported DataAccessor class",
        messageFormat: "[DataAccessor] class must not be static, abstract, a record or file-local. class=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor DataAccessorClassNested { get; } = new(
        id: "SDA0003",
        title: "[DataAccessor] class must not be nested",
        messageFormat: "[DataAccessor] class must not be nested. class=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor DataAccessorClassGeneric { get; } = new(
        id: "SDA0004",
        title: "[DataAccessor] class must not be generic",
        messageFormat: "[DataAccessor] class must not be generic. class=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    // [Naming] は assembly / class / method の全スコープに付くが、検証はコア Generator が一括して行うためこの帯に置く。
    // [Naming] can appear at assembly / class / method scope; the core generator validates all of them, so it lives in this band.
    public static DiagnosticDescriptor NamingValueUndefined { get; } = new(
        id: "SDA0005",
        title: "Undefined NamingConvention value",
        messageFormat: "[Naming] value is not a defined NamingConvention. value=[{0}]",
        category: "Mapping",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor UndefinedEnumValue { get; } = new(
        id: "SDA0006",
        title: "Undefined enum value",
        messageFormat: "Attribute argument is not a defined enum value, and is not used. attribute=[{0}], value=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor InjectNameDuplicated { get; } = new(
        id: "SDA0007",
        title: "[Inject] Name is duplicated",
        messageFormat: "[Inject] Name is declared more than once. class=[{0}], name=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor InjectNameConflictsWithMember { get; } = new(
        id: "SDA0008",
        title: "[Inject] Name conflicts with a member",
        messageFormat: "[Inject] Name conflicts with an existing member. class=[{0}], name=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor InjectTypeNotResolvable { get; } = new(
        id: "SDA0009",
        title: "[Inject] Type may not resolve",
        messageFormat: "[Inject] type may not resolve from IServiceProvider. class=[{0}], type=[{1}], name=[{2}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor ProviderNameEmpty { get; } = new(
        id: "SDA0010",
        title: "[Provider] name is empty",
        messageFormat: "[Provider] has an empty name. class=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor ExecuteConfigProfileInvalid { get; } = new(
        id: "SDA0011",
        title: "[ExecuteConfig] target is invalid",
        messageFormat: "Target type has no [AccessorProfile]. class=[{0}], type=[{1}]",
        category: "Mapping",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor InvalidPropertyValue { get; } = new(
        id: "SDA0012",
        title: "Invalid MSBuild property value",
        messageFormat: "MSBuild property value is not valid, and the default is used. property=[{0}], value=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor ProfileCircularReference { get; } = new(
        id: "SDA0013",
        title: "Profile circular reference",
        messageFormat: "Profile class also has [ExecuteConfig]. class=[{0}]",
        category: "Mapping",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ProviderOnPatternAOnlyAccessor { get; } = new(
        id: "SDA0014",
        title: "[Provider] has no effect",
        messageFormat: "[Provider] is set but there is no Pattern B method. class=[{0}], name=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor InjectNotReferenced { get; } = new(
        id: "SDA0015",
        title: "[Inject] declaration is not referenced",
        messageFormat: "[Inject] Name is never referenced. class=[{0}], name=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor HintNameCollision { get; } = new(
        id: "SDA0016",
        title: "Class name differs only in case",
        messageFormat: "Class name differs only in case from another class, and its source is not generated. class=[{0}], other=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ServiceTypeDuplicated { get; } = new(
        id: "SDA0017",
        title: "Service type has more than one accessor",
        messageFormat: "[DataAccessor] service type is implemented by more than one class, and only the last one is registered. type=[{0}], class=[{1}], registered=[{2}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    // ==================================================================
    // SDA01xx — method structure / command-source exclusivity
    // ==================================================================

    public static DiagnosticDescriptor InvalidMethod { get; } = new(
        id: "SDA0101",
        title: "Invalid DataAccessor method",
        messageFormat: "[DataAccessor] method must be partial. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor PartialMethodAlreadyImplemented { get; } = new(
        id: "SDA0102",
        title: "Partial implementation already exists",
        messageFormat: "A partial implementation is already present. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor MethodNameDuplicated { get; } = new(
        id: "SDA0103",
        title: "[MethodName] is duplicated",
        messageFormat: "[MethodName] is declared on multiple methods. class=[{0}], name=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ProcedureNameEmpty { get; } = new(
        id: "SDA0104",
        title: "[Procedure] name is empty",
        messageFormat: "[Procedure] has an empty name. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor SqlTextEmpty { get; } = new(
        id: "SDA0105",
        title: "[Sql] text is empty",
        messageFormat: "[Sql] has an empty SQL text. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    // 実行種別属性(A 群)は生成マーカーであり必須。コマンドソース属性(B 群)は実行種別を既定しない。
    // The execution-kind attribute (A-group) is the generation marker and mandatory; command-source
    // attributes (B-group) never default it.
    public static DiagnosticDescriptor ExecutionKindMissing { get; } = new(
        id: "SDA0106",
        title: "Execution-kind attribute required",
        messageFormat: "Execution-kind attribute is missing. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    // The execution-kind attributes (A-group) are mutually exclusive.
    public static DiagnosticDescriptor ExecutionKindDuplicated { get; } = new(
        id: "SDA0107",
        title: "Multiple execution-kind attributes",
        messageFormat: "Multiple execution-kind attributes are present. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    // [Procedure] and [DirectSql] (B-group command sources) are mutually exclusive. The QueryBuilder
    // combinations are SDA0107 (core) / SDA1002 (builder); this fills the remaining gap.
    public static DiagnosticDescriptor ProcedureDirectSqlConflict { get; } = new(
        id: "SDA0108",
        title: "[Procedure] combined with [DirectSql]",
        messageFormat: "Command source is ambiguous. method=[{0}]",
        category: "Builder",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor BuilderAndCommandSourceConflict { get; } = new(
        id: "SDA0109",
        title: "Conflicting command source",
        messageFormat: "SQL source is ambiguous. method=[{0}]",
        category: "Builder",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor SqlAndCommandSourceConflict { get; } = new(
        id: "SDA0110",
        title: "[Sql] conflicts with command source",
        messageFormat: "[Sql] cannot be combined with another source. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    // Query 形の CommandBehavior は F17 で固定(SingleResult 等)。reader 形だけが列読み順を呼出側が
    // 制御するため、behavior のオプトインを許す。
    // Query-shape behaviors are fixed by design (F17, SingleResult etc.); only the reader shape lets
    // the caller control the column read order, so only it accepts a behavior opt-in.
    public static DiagnosticDescriptor ReaderBehaviorInvalidMethod { get; } = new(
        id: "SDA0111",
        title: "[ReaderBehavior] on an invalid method",
        messageFormat: "[ReaderBehavior] needs [ExecuteReader]. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    // ==================================================================
    // SDA02xx — parameter / direction
    // ==================================================================

    public static DiagnosticDescriptor DirectSqlFirstParamNotString { get; } = new(
        id: "SDA0201",
        title: "Invalid [DirectSql] first parameter",
        messageFormat: "[DirectSql] first parameter must be string. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor NameDuplicated { get; } = new(
        id: "SDA0202",
        title: "Duplicate [Name]",
        messageFormat: "Multiple members share the same [Name]. method=[{0}], name=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor DbTypeProviderEnumNotWhitelisted { get; } = new(
        id: "SDA0203",
        title: "TEnum is not whitelisted",
        messageFormat: "[DbType<{2}>] TEnum is not in the provider whitelist. method=[{0}], parameter=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor DbTypeAttributeConflict { get; } = new(
        id: "SDA0204",
        title: "Conflicting [DbType] attributes",
        messageFormat: "[DbType] and [DbType<TEnum>] conflict. method=[{0}], parameter=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor AsyncProcedureRefParam { get; } = new(
        id: "SDA0205",
        title: "async [Procedure] with out/ref parameter",
        messageFormat: "async [Procedure] cannot use out/ref. method=[{0}], parameter=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor DirectionOnUnsupportedMethod { get; } = new(
        id: "SDA0206",
        title: "[Direction] on unsupported method",
        messageFormat: "Method kind does not support [Direction]. method=[{0}], parameter=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ReturnValueDirectionNotAllowed { get; } = new(
        id: "SDA0207",
        title: "[Direction(ReturnValue)] not supported",
        messageFormat: "[Direction(ReturnValue)] is not supported. method=[{0}], parameter=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor DirectionRefKindMismatch { get; } = new(
        id: "SDA0208",
        title: "[Direction] conflicts with the modifier",
        messageFormat: "[Direction({2})] conflicts with '{3}'. method=[{0}], parameter=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor DirectSqlCommandTextDirection { get; } = new(
        id: "SDA0209",
        title: "[Direction] on command-text parameter",
        messageFormat: "[Direction] is not allowed here. method=[{0}], parameter=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    // ==================================================================
    // SDA03xx — return shape / mapping / converter
    //
    // Mapping / converter validation is wired by ValueBindingResolver, invoked from
    // AccessorModelBuilder.BuildColumnInfos. Roslyn surfaces `static abstract` interface members as
    // IsAbstract && IsStatic; SDA0307 instead checks that the converter exposes accessible static
    // FromDb/ToDb (implicit interface implementation) so `TConverter.FromDb(...)` binds.
    // ==================================================================

    public static DiagnosticDescriptor UnsupportedReturn { get; } = new(
        id: "SDA0301",
        title: "Unsupported return type",
        messageFormat: "Return type is not supported. method=[{0}], type=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ExecuteReturnInvalid { get; } = new(
        id: "SDA0302",
        title: "Invalid [Execute] return type",
        messageFormat: "[Execute] return type is not supported. method=[{0}], type=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ExecuteReaderInvalidReturn { get; } = new(
        id: "SDA0303",
        title: "Invalid [ExecuteReader] return type",
        messageFormat: "[ExecuteReader] return type is not a data reader. method=[{0}], type=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor TypeHandlerDuplicated { get; } = new(
        id: "SDA0304",
        title: "Multiple [TypeHandler] on same property",
        messageFormat: "Only one [TypeHandler<>] is honored. method=[{0}], property=[{1}]",
        category: "Mapping",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor ConverterNotIValueConverter { get; } = new(
        id: "SDA0305",
        title: "Invalid converter type",
        messageFormat: "Type does not implement IValueConverter<,>. method=[{0}], type=[{1}]",
        category: "Mapping",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ConverterTClrMismatch { get; } = new(
        id: "SDA0306",
        title: "Converter TClr mismatch",
        messageFormat: "Converter TClr does not match the property. method=[{0}], property=[{1}]",
        category: "Mapping",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ConverterStaticAbstractMissing { get; } = new(
        id: "SDA0307",
        title: "Converter implementation is missing",
        messageFormat: "Static FromDb/ToDb implementation is missing. method=[{0}], type=[{1}]",
        category: "Mapping",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor QueryFirstOrDefaultReturnsCollection { get; } = new(
        id: "SDA0308",
        title: "[QueryFirstOrDefault] returns a collection",
        messageFormat: "[QueryFirstOrDefault] must return a single row. method=[{0}], type=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor QueryFirstOrDefaultReturnsNonNullable { get; } = new(
        id: "SDA0309",
        title: "[QueryFirstOrDefault] return type is not nullable",
        messageFormat: "[QueryFirstOrDefault] returns null when no row matches. method=[{0}], type=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor AsyncEnumerableMissingEnumeratorCancellation { get; } = new(
        id: "SDA0310",
        title: "Missing [EnumeratorCancellation]",
        messageFormat: "[EnumeratorCancellation] is missing. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor ExecuteReaderRequiresUsing { get; } = new(
        id: "SDA0311",
        title: "[ExecuteReader] result needs disposal",
        messageFormat: "[ExecuteReader] result must be disposed by the caller. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor NonNullableDbNull { get; } = new(
        id: "SDA0312",
        title: "Non-nullable property may get NULL",
        messageFormat: "Non-nullable property may receive DB NULL. method=[{0}], property=[{1}]",
        category: "Mapping",
        // Info: advisory only. As a warning it would fire on nearly every non-nullable
        // reference-type column and conflict with the project's zero-warning policy.
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor QueryElementHasNoMappableColumns { get; } = new(
        id: "SDA0313",
        title: "No mappable columns",
        messageFormat: "Query element type has no mappable column. method=[{0}], type=[{1}]",
        category: "Mapping",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor QueryElementNotCreatable { get; } = new(
        id: "SDA0314",
        title: "Query element type cannot be created",
        messageFormat: "Query element type cannot be created. method=[{0}], type=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor RecordPrimaryConstructorPath { get; } = new(
        id: "SDA0315",
        title: "Record mapped via primary constructor",
        messageFormat: "Entity record uses positional binding. method=[{0}], type=[{1}]",
        category: "Mapping",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    // ==================================================================
    // SDA04xx — SQL-file resolution
    // ==================================================================

    public static DiagnosticDescriptor SqlFileNameCollision { get; } = new(
        id: "SDA0401",
        title: "SQL file name collision",
        messageFormat: "Multiple SQL files resolve to one name. method=[{0}], name=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor SqlHasSqlFile { get; } = new(
        id: "SDA0402",
        title: "[Sql] has a SQL file",
        messageFormat: "[Sql] must not have a SQL file. method=[{0}], file=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor DirectSqlHasSqlFile { get; } = new(
        id: "SDA0403",
        title: "[DirectSql] has a SQL file",
        messageFormat: "[DirectSql] must not have a SQL file. method=[{0}], file=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor BuilderAndSqlBothPresent { get; } = new(
        id: "SDA0404",
        title: "SQL file conflicts with QueryBuilder",
        messageFormat: "SQL file and QueryBuilder are both present. method=[{0}], file=[{1}]",
        category: "Builder",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ProcedureHasSqlFile { get; } = new(
        id: "SDA0405",
        title: "[Procedure] has a SQL file",
        messageFormat: "[Procedure] must not have a SQL file. method=[{0}], file=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor SqlNotFound { get; } = new(
        id: "SDA0406",
        title: "SQL file not found",
        messageFormat: "Neither a SQL file nor a Builder is specified. method=[{0}], file=[{1}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    // ==================================================================
    // SDA05xx — 2-way SQL parse
    // ==================================================================

    public static DiagnosticDescriptor SqlEmpty { get; } = new(
        id: "SDA0501",
        title: "SQL is empty",
        messageFormat: "SQL text is empty. method=[{0}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor SqlCommentNotClosed { get; } = new(
        id: "SDA0502",
        title: "SQL comment is not closed",
        messageFormat: "A SQL comment is not closed. method=[{0}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor SqlQuoteNotClosed { get; } = new(
        id: "SDA0503",
        title: "SQL quote is not closed",
        messageFormat: "A SQL string literal quote is not closed. method=[{0}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor SqlTokenizeFailed { get; } = new(
        id: "SDA0504",
        title: "Failed to tokenize SQL",
        messageFormat: "SQL could not be tokenized. method=[{0}], detail=[{1}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor SqlUnknownPragma { get; } = new(
        id: "SDA0505",
        title: "Unknown SQL pragma",
        messageFormat: "Unknown SQL pragma '/*!{1} */'. method=[{0}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor SqlCodeBlockBraceUnclosed { get; } = new(
        id: "SDA0506",
        title: "SQL code block has an unclosed brace",
        messageFormat: "Code block has an unclosed brace. method=[{0}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor SqlCodeBlockBraceExtraClose { get; } = new(
        id: "SDA0507",
        title: "SQL code block has an extra brace",
        messageFormat: "Code block has an unmatched closing brace. method=[{0}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ImplicitPropertyCaseConflict { get; } = new(
        id: "SDA0508",
        title: "SQL parameter differs only in case from another name",
        messageFormat: "SQL parameter binds a property of a method parameter, and differs only in case from another name. method=[{0}], parameter=[{1}], argument=[{2}], name=[{3}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor ImplicitPropertyHiddenByMember { get; } = new(
        id: "SDA0509",
        title: "SQL parameter binds a member instead of a property",
        messageFormat: "SQL parameter binds a member of the accessor, and a method parameter also has a property of that name. method=[{0}], parameter=[{1}], argument=[{2}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor InParameterNotCollection { get; } = new(
        id: "SDA0510",
        title: "SQL IN parameter is not a collection",
        messageFormat: "SQL IN parameter is not a collection of values. method=[{0}], parameter=[{1}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor UnusedMethodParameter { get; } = new(
        id: "SDA0511",
        title: "Method parameter is unused in SQL",
        messageFormat: "Method parameter is never used in SQL. method=[{0}], parameter=[{1}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor UndefinedSqlParameter { get; } = new(
        id: "SDA0512",
        title: "Undefined SQL parameter",
        messageFormat: "SQL parameter is neither a method parameter nor a name the accessor can reference, and the method gets no implementation. method=[{0}], parameter=[{1}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor SqlPropertyNotFound { get; } = new(
        id: "SDA0513",
        title: "SQL member is not found",
        messageFormat: "Referenced member is not found, and the method gets no implementation. method=[{0}], parameter=[{1}], member=[{2}], type=[{3}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ImplicitPropertyAmbiguous { get; } = new(
        id: "SDA0514",
        title: "SQL parameter is ambiguous",
        messageFormat: "SQL parameter matches a property of more than one method parameter, and the method gets no implementation. method=[{0}], parameter=[{1}], candidates=[{2}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor ImplicitPropertyConflictsWithPragma { get; } = new(
        id: "SDA0515",
        title: "SQL parameter conflicts with a pragma",
        messageFormat: "SQL parameter matches both a property of a method parameter and a name imported by a pragma, and the method gets no implementation. method=[{0}], parameter=[{1}], argument=[{2}]",
        category: "Sql",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    // ==================================================================
    // SDA06xx — DI registration method
    // ==================================================================

    public static DiagnosticDescriptor InvalidRegistrationMethod { get; } = new(
        id: "SDA0601",
        title: "Invalid DataAccessorRegistration method",
        messageFormat: "[DataAccessorRegistration] method must be a static partial extension of IServiceCollection returning IServiceCollection. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: DiagnosticTags.NotSuppressible);

    public static DiagnosticDescriptor RegistrationNoTarget { get; } = new(
        id: "SDA0602",
        title: "No DataAccessor to register",
        messageFormat: "No [DataAccessor] class matches the registration. method=[{0}]",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);
}
