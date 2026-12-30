# Diagnostics

## Class

| ID | Severity | Description | How to fix |
|---|---|---|---|
| SDA0001 | ❌ Error | `[DataAccessor]` class is not declared `partial` | Declare the class as `partial` |
| SDA0002 | ❌ Error | `[DataAccessor]` class is `static`, `abstract`, a record or file-local, and gets no implementation | Declare the class as a non-abstract, non-file-local `partial class` |
| SDA0003 | ❌ Error | `[DataAccessor]` class is a nested type | Move the class to the top level |
| SDA0004 | ❌ Error | `[DataAccessor]` class is generic | Remove the type parameters from the class |
| SDA0005 | ❌ Error | `[Naming]` specifies an undefined `NamingConvention` value and is treated as `None` | Specify a defined `NamingConvention` value |
| SDA0006 | ❌ Error | `[DbType]`, `[Direction]`, `[ReaderBehavior]` or `[TypeMap]` specifies a value the enum does not define (for flags, not a combination of defined values), and the setting is not used | Specify a defined enum value |
| SDA0007 | ❌ Error | `[Inject]` `Name` is declared more than once in the class | Give each `[Inject]` a unique `Name` |
| SDA0008 | ❌ Error | `[Inject]` `Name` conflicts with a member of the class or the class name | Rename the `[Inject]` declaration |
| SDA0009 | ❌ Error | `[ExecuteConfig]` target type does not have `[AccessorProfile]` | Add `[AccessorProfile]` to the target type |
| SDA0010 | ❌ Error | `[AccessorProfile]` class also has `[ExecuteConfig]`, creating a circular reference | Remove `[ExecuteConfig]` from the profile class |
| SDA0011 | ❌ Error | Class name differs only in case from another class, so the generated file names collide; only the first class (in ordinal order) is generated | Rename one of the classes |
| SDA0012 | ⚠️ Warning | An MSBuild property value (`SmartDataAccessor_SkipLocalsInit`) cannot be parsed, and the default is used | Set `true` or `false` |
| SDA0013 | ⚠️ Warning | `[Inject]` declares a type that may not resolve from `IServiceProvider`, and the runtime throws if it is unregistered | Register the type, or correct the `[Inject]` type |
| SDA0014 | ⚠️ Warning | `[Provider]` has an empty name, so `IDbProviderSelector.GetProvider` receives an empty string | Give `[Provider]` a name, or remove the attribute |
| SDA0015 | ℹ️ Info | `[Provider]` is set but the accessor has no Pattern B method, so the name is never used | Remove `[Provider]`, or add a Pattern B method |
| SDA0016 | ℹ️ Info | `[Inject]` `Name` is referenced neither in SQL nor in user code | Remove the unused `[Inject]` declaration |
| SDA0017 | ⚠️ Warning | More than one `[DataAccessor]` class implements the same interface first, so `DataAccessorRegistry` keeps only the last one (not reported when the assembly has a `[DataAccessorRegistration]` method) | Give each class its own interface, or register them with `[DataAccessorRegistration]` |

## Method structure

| ID | Severity | Description | How to fix |
|---|---|---|---|
| SDA0101 | ❌ Error | `[DataAccessor]` method is not a partial declaration | Declare the method as `partial` |
| SDA0102 | ❌ Error | A partial implementation is already present in source, so the generator cannot emit a second one | Remove the hand-written implementation |
| SDA0103 | ❌ Error | `[MethodName]` is declared on multiple methods and would collide in SQL-file lookup | Give each method a unique `[MethodName]` |
| SDA0104 | ❌ Error | A command-source attribute is present but the execution-kind attribute is missing | Add `[Execute]`, `[ExecuteScalar]`, `[ExecuteReader]`, `[Query]` or `[QueryFirstOrDefault]` |
| SDA0105 | ❌ Error | More than one execution-kind attribute is present; they are mutually exclusive | Leave a single execution-kind attribute |
| SDA0106 | ❌ Error | `[Procedure]` is combined with `[DirectSql]`, so the command source is ambiguous | Specify either `[Procedure]` or `[DirectSql]` |
| SDA0107 | ❌ Error | A QueryBuilder attribute is combined with `[Procedure]` or `[DirectSql]`, so the SQL source is ambiguous | Leave a single command-source attribute |
| SDA0108 | ❌ Error | `[Sql]` is combined with another command-source attribute | Leave a single command-source attribute |
| SDA0109 | ❌ Error | `[ReaderBehavior]` is used on a method that is not `[ExecuteReader]` | Remove `[ReaderBehavior]`, or switch the method to `[ExecuteReader]` |
| SDA0110 | ⚠️ Warning | `[Procedure]` has an empty stored procedure name | Give `[Procedure]` a stored procedure name |
| SDA0111 | ⚠️ Warning | `[Sql]` has an empty SQL text | Give `[Sql]` a SQL text |

## Parameter

| ID | Severity | Description | How to fix |
|---|---|---|---|
| SDA0201 | ❌ Error | `[DirectSql]` requires the first parameter (after conn/tx/CancellationToken) to be `string` | Make the first parameter a `string` command text |
| SDA0202 | ❌ Error | Multiple parameters or properties share the same `[Name]` | Give each member a unique `[Name]` |
| SDA0203 | ❌ Error | Parameter has both `[DbType(DbType)]` and `[DbType<TEnum>]` | Leave a single `[DbType]` attribute |
| SDA0204 | ❌ Error | async `[Procedure]` uses an `out`/`ref` parameter | Switch to a synchronous method, or aggregate into a POCO |
| SDA0205 | ❌ Error | Parameter has `[Direction]` but the method is not `[Procedure]` / `[Execute]` / `[DirectSql]` | Remove `[Direction]`, or change the execution kind |
| SDA0206 | ❌ Error | `[Direction(ReturnValue)]` is not supported; the stored procedure RETURN value maps to the scalar return value of the method | Remove `[Direction(ReturnValue)]` and use the return value |
| SDA0207 | ❌ Error | `[Direction]` conflicts with the parameter modifier | Align `[Direction]` with the `out`/`ref` modifier |
| SDA0208 | ❌ Error | The command-text string parameter on a `[DirectSql]` method is annotated with `[Direction]` | Remove `[Direction]` from the command-text parameter |
| SDA0209 | ⚠️ Warning | `[DbType<TEnum>]` `TEnum` is not in the provider enum whitelist, so the provider-specific `DbType` assignment is skipped | Use a whitelisted provider enum |

## Return / mapping

| ID | Severity | Description | How to fix |
|---|---|---|---|
| SDA0301 | ❌ Error | Return type is not supported (for `[ExecuteScalar]`, also a collection) | Use a supported return type |
| SDA0302 | ❌ Error | `[Execute]` return type is not `int` / `void` / `Task<int>` / `Task` / `ValueTask<int>` / `ValueTask` | Change the return type to one of the supported shapes |
| SDA0303 | ❌ Error | `[ExecuteReader]` return type is not `IDataReader` / `DbDataReader` or their async wrappers | Change the return type to a data reader shape |
| SDA0304 | ❌ Error | Converter type does not implement `IValueConverter<TDb, TClr>` | Implement `IValueConverter<TDb, TClr>` |
| SDA0305 | ❌ Error | Converter declares a `TClr` that does not match the property type | Align `TClr` with the property type |
| SDA0306 | ❌ Error | Converter type does not provide a static implementation of `FromDb`/`ToDb` | Add the static `FromDb`/`ToDb` implementation |
| SDA0307 | ❌ Error | Query element type has no mappable column (public settable/init property or record primary-constructor parameter) | Add a mappable member to the element type |
| SDA0308 | ⚠️ Warning | `IAsyncEnumerable<T>` method has no `CancellationToken` annotated with `[EnumeratorCancellation]` | Add a `CancellationToken` parameter with `[EnumeratorCancellation]` |
| SDA0309 | ⚠️ Warning | Property has multiple `[TypeHandler<>]` attributes; only one converter is honored | Leave a single `[TypeHandler<>]` |
| SDA0310 | ℹ️ Info | `[ExecuteReader]` returns a reader that owns its command, and its connection for Pattern B | Dispose the returned reader with `using` |
| SDA0311 | ℹ️ Info | Property is a non-nullable reference type, so DB NULL falls through as `default!` | Make the property nullable, or guarantee NOT NULL |
| SDA0312 | ℹ️ Info | Entity record is mapped via its primary constructor (positional binding) | No action needed; informational |
| SDA0313 | ❌ Error | `[QueryFirstOrDefault]` returns a collection (`List<T>`, `IEnumerable<T>`, `IAsyncEnumerable<T>`, ...) | Return a single `T?`, or use `[Query]` |
| SDA0314 | ⚠️ Warning | `[QueryFirstOrDefault]` returns a non-nullable reference type, but returns `null` when no row matches | Make the return type nullable |
| SDA0315 | ❌ Error | Query element type cannot be created (an interface, an abstract type, or a class with no accessible constructor callable without arguments, other than a positional record) | Add a constructor without parameters, or use a positional record |

## SQL file resolution

| ID | Severity | Description | How to fix |
|---|---|---|---|
| SDA0401 | ❌ Error | Multiple SQL files resolve to the same logical name | Rename one of the SQL files |
| SDA0402 | ❌ Error | `[Sql]` method has a corresponding SQL file | Remove the SQL file, or drop `[Sql]` |
| SDA0403 | ❌ Error | `[DirectSql]` method has a corresponding SQL file | Remove the SQL file, or drop `[DirectSql]` |
| SDA0404 | ❌ Error | Both a SQL file and a QueryBuilder attribute are present, so resolution is ambiguous | Remove the SQL file, or drop the QueryBuilder attribute |
| SDA0405 | ❌ Error | `[Procedure]` method has a corresponding SQL file | Remove the SQL file, or drop `[Procedure]` |
| SDA0406 | ❌ Error | Neither a SQL file nor a Builder is specified; an additional file is expected | Add the SQL file, or specify a QueryBuilder attribute |

## 2-way SQL

| ID | Severity | Description | How to fix |
|---|---|---|---|
| SDA0501 | ❌ Error | A SQL comment is not closed | Close the comment |
| SDA0502 | ❌ Error | A SQL string literal quote is not closed | Close the quote |
| SDA0503 | ❌ Error | SQL could not be tokenized | Fix the SQL reported in `detail` |
| SDA0504 | ❌ Error | SQL pragma is not `!helper` or `!using` | Use a supported pragma |
| SDA0505 | ❌ Error | A `/*% %/` code block opens a brace that is never closed | Balance the braces across the code blocks |
| SDA0506 | ❌ Error | A `/*% %/` code block has a closing brace with no matching opening brace | Balance the braces across the code blocks |
| SDA0507 | ❌ Error | SQL parameter is neither a method parameter, a property of an object parameter, nor a name the accessor can reference (a member of the class, an `[Inject]` name, a `ScriptHelper` method, a type or namespace in scope), and the method only gets a throwing implementation | Add the method parameter, or correct the SQL |
| SDA0508 | ❌ Error | `/*@ x.y */` references a member that the parameter type does not have (members the accessor can access, interface members and extension members count), and the method only gets a throwing implementation | Correct the member name, or add the member |
| SDA0509 | ⚠️ Warning | SQL is empty | Provide the SQL text |
| SDA0510 | ℹ️ Info | Method parameter (other than a connection, transaction or `CancellationToken`) is declared but never referenced in SQL | Remove the parameter, or reference it in SQL |
| SDA0511 | ❌ Error | SQL parameter matches a property of more than one method parameter, and the method only gets a throwing implementation | Write the parameter name, as in `/*@ filter.Code */` |
| SDA0512 | ❌ Error | SQL parameter matches both a property of a method parameter and a name imported by `!using` / `!helper`, and the method only gets a throwing implementation | Write the parameter name, as in `/*@ filter.Code */` |
| SDA0513 | ⚠️ Warning | SQL parameter binds a property of a method parameter, and differs only in case from a method parameter, a member of the class or an `[Inject]` name | Write the parameter name, as in `/*@ entity.Version */`, or correct the case |
| SDA0514 | ⚠️ Warning | SQL parameter binds a member of the class or an `[Inject]` name, and a method parameter also has a property of that name | Write the parameter name, as in `/*@ entity.Code */`; to keep the member, write `this.` or the type name, or rename it |
| SDA0515 | ❌ Error | SQL IN parameter (`/*@ ids */(...)`) is not an `IEnumerable<T>`, or is a `string` | Pass a collection of the values |

## DI registration

| ID | Severity | Description | How to fix |
|---|---|---|---|
| SDA0601 | ❌ Error | `[DataAccessorRegistration]` method is not a `static partial` extension method taking and returning `IServiceCollection` (with or without `?`) in a top-level, non-file-local class, and only gets a throwing implementation | Declare `static partial IServiceCollection M(this IServiceCollection services);` in a `static partial class` |
| SDA0602 | ⚠️ Warning | No `[DataAccessor]` class matches the registration method, so it registers nothing | Add an accessor, or correct the `Namespace` filter |

## Query builder

| ID | Severity | Description | How to fix |
|---|---|---|---|
| SDA1001 | ❌ Error | A QueryBuilder attribute is on a method whose class is not `partial` | Declare the containing class as `partial` |
| SDA1002 | ❌ Error | More than one QueryBuilder attribute is present | Leave a single QueryBuilder attribute |
| SDA1003 | ❌ Error | QueryBuilder attribute specifies neither an entity type nor a table name | Specify the entity type with `typeof(T)`, or set `Table` |
| SDA1004 | ❌ Error | An entity property `[DbType]` specifies a value the enum does not define, and it is not used | Specify a defined `DbType` value |
| SDA1005 | ❌ Error | QueryBuilder needs an entity type to determine the column list | Specify the entity type with `typeof(T)` |
| SDA1006 | ❌ Error | Entity has no property marked `[Key]`, which an `Update` (it would update every row), a Postgres `Upsert`, a SQL Server `Merge`, or a `Delete` / `SelectSingle` that takes the entity requires | Mark the key property with `[Key]` |
| SDA1007 | ⚠️ Warning | `[TypeMap]` declares a `DbType` that conflicts with `[TypeHandler<>]`; `[TypeHandler]` takes precedence | Remove the conflicting `[TypeMap]` `DbType` |
| SDA1008 | ⚠️ Warning | Entity has no property marked `[Key]`, so a `Delete` / `SelectSingle` / MySQL `Upsert` builder uses the parameters or unique indexes instead of the key | Mark the key property with `[Key]` |
| SDA1009 | ❌ Error | An entity property has both `[DbType(DbType)]` and `[DbType<TEnum>]` | Leave a single `[DbType]` attribute |
| SDA1010 | ⚠️ Warning | An entity property `[DbType<TEnum>]` `TEnum` is not in the provider enum whitelist, so the provider-specific `DbType` assignment is skipped | Use a whitelisted provider enum |
| SDA1011 | ❌ Error | An entity property converter type does not implement `IValueConverter<TDb, TClr>` (reported when the builder binds the entity's values or a parameter uses the property's attributes, unless SDA0304 reports it for the result) | Implement `IValueConverter<TDb, TClr>` |
| SDA1012 | ❌ Error | An entity property converter declares a `TClr` that does not match the property type (reported when the builder binds the entity's values or a parameter uses the property's attributes, unless SDA0305 reports it for the result) | Align `TClr` with the property type |
| SDA1013 | ❌ Error | An entity property converter type does not provide a static implementation of `FromDb`/`ToDb` (reported when the builder binds the entity's values or a parameter uses the property's attributes, unless SDA0306 reports it for the result) | Add the static `FromDb`/`ToDb` implementation |
| SDA1014 | ⚠️ Warning | An entity property has multiple `[TypeHandler<>]` attributes; only one converter is honored (reported when the builder binds the entity's values or a parameter uses the property's attributes, unless SDA0309 reports it for the result) | Leave a single `[TypeHandler<>]` |
| SDA1015 | ⚠️ Warning | A method parameter (other than a connection, transaction or `CancellationToken`) is never used by the builder, e.g. a condition on `Select` / `Count`, or a parameter next to the entity | Remove the parameter, or write the statement in 2-way SQL |
