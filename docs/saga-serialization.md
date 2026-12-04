# Saga data serialization

SQL Persistence stores each saga instance as one row. The `Data` column holds the saga data as JSON, written by Newtonsoft.Json or by System.Text.Json. A marker in the `Metadata` column records which serializer wrote the current `Data`. The persister reads and updates every row with the serializer that wrote it. The serializer setting selects only the format of new instances.

[System.Text.Json saga data with a per-row format marker](decisions/2026-12-04-system-text-json-saga-data-per-row-format.md) records why the design works this way and which alternatives were rejected. Usage documentation is on [docs.particular.net](https://docs.particular.net/persistence/sql/saga).

## Row formats

The internal enum `SagaDataFormat` names the two row formats: `NewtonsoftJson` and `SystemTextJson`. The public enum `SagaDataSerializer` selects the format of new instances. Its extra value `Default` means that a setting makes no choice.

| Operation | Row as read | Command | `Data` | `Metadata` | `Concurrency` |
|---|---|---|---|---|---|
| Save, new-instance format `NewtonsoftJson` | none | `SaveCommand` | Newtonsoft.Json | `OriginalMessageId`, `Originator` | 1 |
| Save, new-instance format `SystemTextJson` | none | `SaveCommand` | System.Text.Json | `OriginalMessageId`, `Originator`, `DataFormat` = `SystemTextJson:1` | 1 |
| Update | `NewtonsoftJson` | `UpdateCommand` | Newtonsoft.Json | not written | `@Concurrency + 1` |
| Update | `SystemTextJson` | `UpdateWithMetadataCommand` | System.Text.Json | rewritten, `DataFormat` = `SystemTextJson:<new Concurrency>` | `@Concurrency + 1` |
| Complete | either | `CompleteCommand` | row deleted | row deleted | row deleted |

Every saga uses the same `SaveCommand`, `UpdateCommand`, `CompleteCommand` and select commands. `UpdateWithMetadataCommand` is `UpdateCommand` plus the assignment `Metadata = @Metadata`. `RuntimeSagaInfo` builds it for every saga at startup, and the persister runs it only for `SystemTextJson` rows. A saga that never stores new instances with System.Text.Json therefore never runs it.

Get resolves the row format from the marker and the row's `Concurrency` before it reads `Data`. Get then records what it read in the context. `NServiceBus.Persistence.Sql.Concurrency` holds the `Concurrency` of the latest load, as in released versions. `NServiceBus.Persistence.Sql.StoredSagaRows` holds `StoredSagaRows`, a list of the loads in the context with the saga data type, the saga Id, the format, and the `Originator` and `OriginalMessageId` of each. The list starts with the first `SystemTextJson` row loaded in the context. Every later load adds an entry, `NewtonsoftJson` rows included. A context that loads only `NewtonsoftJson` rows therefore gets no list and no extra allocation.

Update looks up the latest entry with the type and the Id of the saga data, and writes the format and `Metadata` values of that entry. The type is part of the match because sagas of different types live in different tables and can share an Id. A handler or custom finder that loads several sagas in one context therefore cannot apply one saga's row state to another. Without an entry, Update treats the row as `NewtonsoftJson`. The row stays consistent in that case: the update leaves `Metadata` untouched, so any marker becomes stale. When the Newtonsoft.Json feature switch was off at startup, Update without an entry fails with a plain exception that asks to load the saga with the same context first. Update does not read the switch. It uses `RuntimeSagaInfo.NewtonsoftJsonSupported`, which is true when startup created the Newtonsoft.Json serializer for the saga. `Concurrency` stays a single entry for both formats. After interleaved loads of different sagas, an update uses the `Concurrency` of the latest load. It then fails with the optimistic concurrency exception, or, when that value happens to equal the row's `Concurrency`, overwrites a concurrent change, as in released versions. The marker stays consistent in both cases, because the stamp is derived from the `Concurrency` the statement writes.

### Why Update writes the format it read

The persister never converts a row. A change of the serializer setting affects only rows inserted afterwards, and switching a saga back to Newtonsoft.Json leaves its `SystemTextJson` rows readable. Converting a `NewtonsoftJson` row would mean reading, with System.Text.Json, text that the user's Newtonsoft.Json settings shaped. System.Text.Json applies none of those settings. Converting a `SystemTextJson` row would need Newtonsoft.Json, which a trimmed application may have removed.

The cost is that a `NewtonsoftJson` row keeps its format until the saga completes. Newtonsoft.Json stays required while such rows exist. [Counting rows by format](#counting-rows-by-format) shows how to find them.

## The data format marker

The marker is the `DataFormat` key in the `Metadata` JSON object. Only `SystemTextJson` rows have it.

```text
value       = format-name ":" stamp
format-name = 1*(ASCII letter / ASCII digit)   ; the persister writes and knows only "SystemTextJson"
stamp       = 1*DIGIT                          ; an Int32 parsed with NumberStyles.None: no sign, no white space
```

`SagaDataFormatMarker.Create` writes the value with the invariant culture. `SagaDataFormatMarker.Evaluate` splits the value at the first `:` and accepts leading zeros in the stamp. Get evaluates the marker together with the row's `Concurrency`:

| Marker | Stamp | Result |
|---|---|---|
| absent, or JSON `null` | not applicable | `NewtonsoftJson` |
| well-formed, any format name | not equal to `Concurrency` | `NewtonsoftJson` (stale marker) |
| `SystemTextJson` | equal to `Concurrency` | `SystemTextJson` |
| another format name | equal to `Concurrency` | error: format unknown to the persister |
| malformed | any | error: unrecognized data format marker |

A marker is malformed when it has no `:`, when its format name is empty or contains other characters, or when its stamp is not an Int32 in the form above. `StoredSagaMetadata` returns a number or a boolean value as its text, and an object or array value as its raw JSON, so these values are malformed too.

### Why the stamp makes the marker valid

Every writer of every version uses optimistic concurrency. Its update sets `Concurrency = @Concurrency + 1` in a statement guarded by `Concurrency = @Concurrency`. A writer that does not know the marker leaves `Metadata` untouched. After such a write, the stamp is lower than `Concurrency` and stays lower, because `Concurrency` only increases. The row then reads as `NewtonsoftJson`, which is the format that writer used.

The persister writes `Data`, `Metadata` and `Concurrency` of a `SystemTextJson` row in one guarded statement. The stamp therefore equals `Concurrency` only when a System.Text.Json write was the last write. When the guard fails, the statement changes none of the three columns.

### Why Metadata is rewritten only for System.Text.Json rows

A `SystemTextJson` row needs a new stamp on every write, so its update must write `Metadata`. A `NewtonsoftJson` row needs no marker. Its update leaves `Metadata` untouched, which makes any earlier marker stale. Keeping that update unchanged also keeps the SQL of sagas that never use System.Text.Json identical to the SQL of released versions.

The `SystemTextJson` update writes `Originator` and `OriginalMessageId` from the values that Get read, not from the saga data. Both formats therefore keep the values written at insert, even when a handler assigns new ones. The update writes only the three keys it knows, so it drops any other key in `Metadata`.

## Rules for every writer

Format detection stays correct only while every writer of every version follows these rules. A change that breaks one of them makes some version read `Data` with the wrong serializer.

1. A writer of Newtonsoft.Json `Data` leaves `Metadata` untouched, or writes it without a `DataFormat` key.
2. A writer of System.Text.Json `Data` writes `Data`, `Metadata` with the new stamp, and `Concurrency` in one statement guarded by the `Concurrency` it read.
3. Every update increments `Concurrency`. Nothing resets or decreases it while the row exists. Save inserts `SqlDialect.InitialConcurrency`, which is 1, and the marker of a new row uses the same constant.
4. Every value in `Metadata` is a JSON string. Released versions deserialize `Metadata` into a `Dictionary<string, string>`, which fails on object and array values.
5. A new format uses the same `name:stamp` value and the same stamp rule. A version that knows only `SystemTextJson` then reads a stale marker of that format as `NewtonsoftJson` and fails with a clear error on a current one. Any other value shape fails as malformed, even when a later update made it stale.
6. A new `Metadata` key is optional for every reader, because the persister drops keys that it does not know when it updates a `SystemTextJson` row.

## Selecting the format of new instances

Three settings select the format of new instances. The first one in this order whose value is not `SagaDataSerializer.Default` decides:

1. `SagaSettings.NewInstanceSerializer<TSaga>(SagaDataSerializer)`, the per-saga setting. Passing `Default` removes the per-saga value.
2. `SqlSagaAttribute.NewInstanceSerializer` on the saga class. The attribute is not inherited.
3. `SagaSettings.NewInstanceSerializer(SagaDataSerializer)`, the endpoint default.

When no setting decides, new instances use Newtonsoft.Json. `NewInstanceSerializerResolver` resolves the format once per saga at startup. `RuntimeSagaInfo` keeps the result in `NewInstanceFormat` and its origin in `NewInstanceFormatSource`. The format affects Save only.

A per-saga setting for a saga that the endpoint does not host logs a warning and has no other effect. An attribute value applies to every endpoint that hosts the saga, so a saga library that sets it changes the format for every endpoint that uses the library. The per-saga setting overrides the attribute. Saga libraries should leave the attribute at `Default`.

`NewInstanceSerializer` is a named property of the attribute, so the attribute constructor keeps its three parameters. `SagaMetadataGenerator` and the `NSBSQLP0001` analyzer ignore the property. The serializer choice does not change the table scripts.

## System.Text.Json options

One read-only `JsonSerializerOptions` instance per endpoint reads and writes every `SystemTextJson` row. It also reads the `SystemTextJson` rows of sagas that store new instances with Newtonsoft.Json. Every instance of a scaled-out endpoint must use equivalent options.

When `SagaSettings.SystemTextJsonOptions` is not called, `SagaJsonOptions.CreateDefault` builds these options:

| Option | Value | Reason |
|---|---|---|
| `TypeInfoResolver` | reflection-based when `JsonSerializer.IsReflectionEnabledByDefault` is true, otherwise an empty resolver | The SDK disables reflection-based serialization for trimmed and Native AOT applications, which must supply type information. |
| `PreferredObjectCreationHandling` | `Populate` | Get-only collections and objects are read back. |
| `IncludeFields` | `true` | Newtonsoft.Json stores public fields. |
| `PropertyNameCaseInsensitive` | `true` | Newtonsoft.Json matches names case-insensitively. |
| `NumberHandling` | `AllowNamedFloatingPointLiterals` | NaN and infinity are stored as strings, which released versions can read. |
| `AllowOutOfOrderMetadataProperties` | `true` | PostgreSQL `jsonb` and MySQL `json` reorder keys, including `$type`. |
| `Encoder` | `NonAsciiPreservingJavaScriptEncoder` | PostgreSQL 10 to 12 reject `\u` escapes above U+007F in `jsonb` when the database encoding is not UTF-8. |

The other options keep the System.Text.Json defaults: compact output, enums as numbers, and every member written, because `DefaultIgnoreCondition` is `Never`. Writing default values keeps round trips exact. Newtonsoft.Json with the package settings omits them, so a member whose initializer differs from the type default reads back as the initializer value.

`SagaJsonOptions.Create` processes options passed to `SagaSettings.SystemTextJsonOptions` once at startup:

1. It copies them, so later changes to the passed instance have no effect.
2. It sets `AllowOutOfOrderMetadataProperties` to `true`.
3. It sets `Encoder` to `NonAsciiPreservingJavaScriptEncoder` when `Encoder` is null.
4. It sets `TypeInfoResolver` to the default resolver above when `TypeInfoResolver` is null. A resolver that the user supplies is the only source of type information. The persister never combines it with reflection.
5. It makes the copy read-only.

The persister applies none of the other defaults to user options. Without `Populate`, collections and objects in members without a setter are not read back. Without `IncludeFields`, System.Text.Json drops public fields. Without `PropertyNameCaseInsensitive`, stored names must match the member names including case. Without `AllowNamedFloatingPointLiterals`, saving or loading a NaN or infinite value fails with `SerializationException`, and the startup checks warn about such members. The `SagaSettings.SystemTextJsonOptions` remarks list the same defaults.

The settings of `[JsonSourceGenerationOptions]` apply to the options of the generated context, such as `MyContext.Default.Options`. They do not apply to new options whose `TypeInfoResolver` is the context.

`SystemTextJsonSagaDataSerializer` clears `Id`, `Originator` and `OriginalMessageId` before it writes and restores them afterwards, as the Newtonsoft.Json path does. `Data` therefore contains an empty `Id` and null `Originator` and `OriginalMessageId`. Get sets these three values from the `Id` and `Metadata` columns.

## Settings per row format

| Setting | `NewtonsoftJson` rows | `SystemTextJson` rows |
|---|---|---|
| `SagaSettings.JsonSettings` | read and write | not used |
| `SagaSettings.JsonSettingsForVersion` | read, selected by the stored `SagaTypeVersion` | not used; no System.Text.Json equivalent exists |
| `SagaSettings.ReaderCreator` | read | not used |
| `SagaSettings.WriterCreator`, both overloads | write | not used |
| PostgreSQL check that a `TypeNameHandling` other than `None` comes with `MetadataPropertyHandling.ReadAhead` | at startup, and when a version-specific setting is first used | not used; `AllowOutOfOrderMetadataProperties` is set instead |
| `SagaSettings.SystemTextJsonOptions` | not used | read and write |

The Newtonsoft.Json settings apply to the `NewtonsoftJson` rows of every saga, including sagas that store new instances with System.Text.Json. When the Newtonsoft.Json feature switch is off, the persister applies none of these settings and skips the PostgreSQL check.

## Startup checks

`SagaInfoCache` runs these checks while `SqlSagaFeature` sets up the endpoint, so an error stops the endpoint from starting. Warnings go to the log and to `SagaInfoCache.StartupWarnings`.

For every saga:

- An undefined `SqlSagaAttribute.NewInstanceSerializer` value is an error: `Saga '<saga>' has an undefined SqlSagaAttribute.NewInstanceSerializer value '<value>'.`
- When the Newtonsoft.Json feature switch is off, a saga that stores new instances with Newtonsoft.Json is an error: `Saga '<saga>' stores new instances with Newtonsoft.Json, but Newtonsoft.Json saga serialization is disabled by the runtime switch 'NServiceBus.Persistence.Sql.Sagas.NewtonsoftJsonSupported'. ...`
- A per-saga setting for a saga that the endpoint does not host is a warning.

For every saga that stores new instances with System.Text.Json, `SagaDataContractValidator` walks the type information of the saga data type. It reads only `JsonTypeInfo` metadata, so it works with source-generated type information. It visits member types, collection element types, dictionary value types and the derived types of polymorphic types. It skips members that have their own converter, and members marked `[JsonIgnore]`, which System.Text.Json neither writes nor reads. It checks members with a conditional `[JsonIgnore]` (`WhenWritingNull`, `WhenWritingDefault`, `WhenWriting`) and write-only members. It checks members with `[JsonIgnore(Condition = JsonIgnoreCondition.WhenReading)]` too, but does not warn that they are written but not read back, because that is what the condition asks for. When it finds several errors, startup reports the first.

Errors:

- The options have no type information for the saga data type. When the user's options have a `TypeInfoResolver`, the message asks to add the type to that `JsonSerializerContext`. Otherwise it states that reflection-based serialization is disabled and asks for options with a `JsonSerializerContext`.
- System.Text.Json cannot build a contract, for example because of conflicting property names. System.Text.Json builds the contracts of nested types together with the saga data type, so an error in a nested type is reported for the saga data type, and the inner message names the nested type.
- A member or collection element has an abstract or interface type with an object contract and no polymorphism metadata. System.Text.Json would write only the members of that type and could not read the saga back.
- A member holds a dictionary, directly or nested in collections, whose key type has an object or collection contract, is `object`, or is a `Nullable<T>`. System.Text.Json writes keys as property names, which these types do not support, and `object` keys cannot be read back.

Warnings:

- A member has no setter that System.Text.Json uses and no constructor parameter, so its value is written but not read back. The check covers two cases. A member whose setter is not public and that has no `[JsonInclude]`, such as `int Count { get; private set; }`, gets a message that names the non-public setter. The message offers a public setter, `[JsonInclude]` or `[JsonIgnore]`. With the reflection-based resolver, `[JsonInclude]` works with any setter. With a source-generated `JsonSerializerContext`, it works only when the generated code can access the setter, for example an `internal` or `protected internal` setter in the assembly of the context. For a `private`, `protected` or `private init` setter, the build reports SYSLIB1038 and the first use of the type information throws `InvalidOperationException`. A member without any setter gets a warning only when it holds an object or a collection that System.Text.Json does not populate. System.Text.Json populates such a member only when `Populate` is in effect, the declaring type has a parameterless constructor, the member type is a reference type, and the member type is an object or a collection that System.Text.Json can create.
- A member has the type `object`, or holds a collection of `object` values. System.Text.Json reads these values back as `JsonElement`.
- Members hold `double`, `float` or `Half` values, nullable or not, directly or as collection elements, and their number handling does not include `AllowNamedFloatingPointLiterals`. The saga then cannot be saved or loaded while one of these values is NaN or infinity. The check takes the number handling of the member, then of the declaring type, then of the options. Startup logs one warning per saga that lists every such member, nested types included, in contract order.

The checks do not detect:

- public fields that options without `IncludeFields` drop;
- dictionary keys whose type information looks like that of a supported key but that System.Text.Json cannot write as a property name: `byte[]`, `ReadOnlyMemory<byte>`, `JsonElement`, `JsonNode`, and types whose `[JsonConverter]` does not override `ReadAsPropertyName` and `WriteAsPropertyName`; the first Save fails with `SerializationException`, and the trim-safe metadata does not show whether a converter overrides these methods;
- members of a nested type with `init` or positional members, under a source-generated context with `Populate`, which is the package default; the load fails with `SerializationException` wrapping "Setting init-only properties is not supported in source generation mode" when the saga data already holds an instance of that nested type before the load, for example from an initializer;
- Newtonsoft.Json attributes such as `[JsonProperty]` or `[JsonIgnore]` from Newtonsoft.Json, which System.Text.Json ignores.

Each of these workarounds avoids the failure with nested `init` or positional members:

- mark the member `[JsonObjectCreationHandling(JsonObjectCreationHandling.Replace)]`;
- leave the member null when the saga data is constructed;
- use options without `Populate`;
- use the reflection-based resolver.

A get-only collection that its constructor fills with items gets those items again on every load, with either serializer.

A saga that stores new instances with Newtonsoft.Json gets no System.Text.Json check. When it has `SystemTextJson` rows, the persister resolves their type information on the first read.

## Errors at runtime

| Condition | Exception |
|---|---|
| System.Text.Json or Newtonsoft.Json fails to write or read `Data`, including a null document | `NServiceBus.Persistence.Sql.SerializationException` |
| `Metadata` is empty, a JSON `null`, not standard JSON, or a known key other than `DataFormat` holds an object or array | `NServiceBus.Persistence.Sql.SerializationException` |
| A current marker names an unknown format | `Exception`: `The data of saga '<saga>' with Id '<id>' is stored in the format '<name>', which this version of NServiceBus.Persistence.Sql cannot read. ...` |
| The marker is malformed | `Exception`: `The saga row of '<saga>' with Id '<id>' has an unrecognized data format marker '<value>' in its Metadata column.` |
| A `SystemTextJson` row, and the options have no type information for the saga data type | `Exception`: `The data of saga '<saga>' with Id '<id>' is stored with System.Text.Json, but the System.Text.Json options have no type information for '<type>'. ...` |
| Update of a saga that no load in the context read as a `SystemTextJson` row, and the Newtonsoft.Json feature switch was off at startup | `Exception`: `Cannot update saga '<saga>' with Id '<id>' because no load in this context read it as a System.Text.Json row, and Newtonsoft.Json saga serialization is disabled by the runtime switch ... Load the saga with the same context before updating it.` |
| A `NewtonsoftJson` row, and the Newtonsoft.Json feature switch was off at startup | `Exception`: `The data of saga '<saga>' with Id '<id>' is stored with Newtonsoft.Json, but Newtonsoft.Json saga serialization is disabled by the runtime switch ...` |

`SqlSagaFeature` registers `SerializationException` as unrecoverable, so the message moves to the error queue without retries. The format and configuration errors are plain exceptions and go through recoverability, because a deployment change fixes them and the retried message then succeeds. The persister raises them before it parses `Data`. `JsonPersistenceSerializer` receives type information that is already resolved, so a contract error that occurs while resolving type information for a read surfaces as the System.Text.Json exception, not as `SerializationException`. Marker evaluation never throws `SerializationException`.

## Rollout and rollback

Introduce System.Text.Json for a saga in this order:

1. Upgrade every instance of the endpoint to a version that knows the marker. Storage does not change.
2. Deploy the System.Text.Json configuration to every instance: the options, which trimmed and Native AOT applications need for type information, and any System.Text.Json attributes on the saga data types.
3. Select System.Text.Json for new instances and deploy.

Steps 1 and 2 must complete on every instance before step 3. An instance of a released 9.0.x or 9.1.x version that shares the table reads a `SystemTextJson` row with Newtonsoft.Json and the user's Newtonsoft.Json settings, and ignores the `DataFormat` key. Its update writes Newtonsoft.Json `Data` and leaves `Metadata` untouched. The marker becomes stale, and every version reads the row as `NewtonsoftJson` afterwards.

The compatibility tests run the released 9.0.8 and 9.1.1 packages against `SystemTextJson` rows written with the default options, on SQL Server, PostgreSQL, MySQL and Oracle. Both versions behave the same:

| Saga data written with System.Text.Json | Result in 9.0.8 and 9.1.1 |
|---|---|
| Strings, integers, `bool`, `Guid`, `DateTime`, `DateTimeOffset`, `decimal`, `double` and `float` including NaN and infinity, enums, nullable values, `byte[]`, `ReadOnlyMemory<byte>`, nested objects with public setters, lists, get-only lists, dictionaries with string or integer keys, public fields | Read correctly. |
| Names written with the camelCase naming policy | Read correctly, because Newtonsoft.Json matches names case-insensitively. |
| Members renamed with `[JsonPropertyName]` | Read as the default value. The update stores the loss. |
| Non-public members included with `[JsonInclude]` | Read as the default value. The update stores the loss. |
| Names written with the snake_case naming policy | Multi-word members read as the default value. The update stores the loss. |
| A member with an initializer, stored with the default value of its type | Read as the initializer value. The update stores it. |
| An abstract member with System.Text.Json polymorphism and short discriminators such as `circle` | The read fails with `SerializationException` and the message moves to the error queue. The row is unchanged. `TypeNameHandling.Auto` in the released instance's Newtonsoft.Json settings does not change that. |
| The same, with discriminators equal to the Newtonsoft.Json type names (`Namespace.Type, Assembly`) and `TypeNameHandling.Auto` and `MetadataPropertyHandling.ReadAhead` in the released instance's Newtonsoft.Json settings | Read correctly. |

Unit tests with the released Newtonsoft.Json settings also read `DateOnly` and `TimeOnly` correctly, and read `object` members as Newtonsoft.Json values instead of `JsonElement`.

On MySQL, the `json` column stores a `decimal` with more digits than a `double` holds as a `double`, for every writer of either format. `12345678901234567890.123456789` reads back as `12345678901234567000`.

Rolling back to a released 9.0.x or 9.1.x version after `SystemTextJson` rows exist is therefore safe only for saga data in the shapes that read correctly. Rolling back to a version that knows the marker, with System.Text.Json deselected, keeps `SystemTextJson` rows in their format, so the options must still cover their saga data types.

## Stored text

### Metadata

`StoredSagaMetadata` writes `Metadata` for every saga, in both formats, with a `Utf8JsonWriter` and `NonAsciiPreservingJavaScriptEncoder`. These are the writer and encoder of the outbox ([#2206](https://github.com/Particular/NServiceBus.Persistence.Sql/pull/2206)). Loading or storing a saga therefore needs neither Newtonsoft.Json nor reflection for `Metadata`. Released versions write `Metadata` with Newtonsoft.Json, so a reader who compares rows sees these differences:

- The text is compact instead of indented.
- `<`, `>`, `&`, `'`, `+` and the backtick are written as `\u003C`, `\u003E`, `\u0026`, `\u0027`, `\u002B` and `\u0060`. Released versions write them raw. The escapes keep the text safe when a web tool renders it.
- Control characters without a short escape use upper-case hexadecimal digits, for example `\u001F`. Released versions write `\u001f`.
- A lone UTF-16 surrogate in `Originator` or `OriginalMessageId` is written as U+FFFD. Released versions write it raw. The reader also turns a raw lone surrogate in the column into U+FFFD, so such a value does not survive a round trip. Only invalid strings are affected, but `OriginalMessageId` comes from a header of an incoming message.

Everything else matches released versions apart from the indentation: the key order, omitted null values, `{}` for a row without values, the short escapes such as `\r`, `\n`, `\t`, `\"` and `\\`, the escapes of U+0085, U+2028 and U+2029, and unescaped `/`, emoji and other non-ASCII characters. Released versions read the new text to equal values, except for lone surrogates. MySQL stores `Metadata` as `json` and normalizes the text of every writer.

`StoredSagaMetadata.Deserialize` reads `Originator`, `OriginalMessageId` and `DataFormat`, and skips other keys of any shape. It accepts indented or compact text, comments and trailing commas. It returns numbers and booleans as their text, as released versions do.

### Data

With the default options, System.Text.Json writes compact `Data` with every member. Newtonsoft.Json with the package settings writes indented `Data` without default values. PostgreSQL `jsonb` and MySQL `json` store a normalized form of both. Queries that use JSON functions, such as `json_value`, `->>` or `json_extract`, match both formats. A `LIKE` over the raw `Data` text on SQL Server or Oracle does not match the characters that System.Text.Json escapes.

## Counting rows by format

Newtonsoft.Json can be removed from the saga path only when no `NewtonsoftJson` row remains. These queries count the rows of one saga table by format. A row counts as `SystemTextJson` when its marker equals `SystemTextJson:` followed by its `Concurrency`, which is the text that `SagaDataFormatMarker.Create` writes. Replace the table name with the saga table.

SQL Server (`Metadata` is `nvarchar(max)`):

```sql
select DataFormat, count(*) as Instances
from (
    select case
        when json_value(Metadata, '$.DataFormat') = concat('SystemTextJson:', Concurrency) then 'SystemTextJson'
        else 'NewtonsoftJson'
    end as DataFormat
    from [dbo].[Endpoint_OrderSaga]
) as sagas
group by DataFormat;
```

PostgreSQL (`Metadata` is `text`):

```sql
select "DataFormat", count(*) as "Instances"
from (
    select case
        when ("Metadata"::json ->> 'DataFormat') = 'SystemTextJson:' || "Concurrency" then 'SystemTextJson'
        else 'NewtonsoftJson'
    end as "DataFormat"
    from "public"."Endpoint_OrderSaga"
) as sagas
group by "DataFormat";
```

MySQL (`Metadata` is `json`):

```sql
select DataFormat, count(*) as Instances
from (
    select case
        when Metadata->>'$.DataFormat' = concat('SystemTextJson:', Concurrency) then 'SystemTextJson'
        else 'NewtonsoftJson'
    end as DataFormat
    from `Endpoint_OrderSaga`
) as sagas
group by DataFormat;
```

Oracle (`Metadata` is `clob`):

```sql
select DataFormat, count(*) as Instances
from (
    select case
        when json_value(metadata, '$.DataFormat') = 'SystemTextJson:' || concurrency then 'SystemTextJson'
        else 'NewtonsoftJson'
    end as DataFormat
    from "ORDERSAGA"
) sagas
group by DataFormat;
```

## Trimming and Native AOT

### Newtonsoft.Json feature switch

The runtime switch `NServiceBus.Persistence.Sql.Sagas.NewtonsoftJsonSupported` controls Newtonsoft.Json saga serialization. `SagaSerializationSwitches.NewtonsoftJsonSupported` reads it. When the switch is unset or `true`, Newtonsoft.Json is available. When it is `false`:

- the persister creates no Newtonsoft.Json serializer and applies none of the Newtonsoft.Json settings;
- startup fails for every saga that stores new instances with Newtonsoft.Json;
- reading a `NewtonsoftJson` row fails, including a row with a stale marker.

The persister reads the switch once per saga at startup, so changing it while the endpoint runs has no effect. Set the switch to `false` only after every saga stores new instances with System.Text.Json and the queries above find no `NewtonsoftJson` rows. The package does not set the switch. An application sets it in its project file, so that trimming sees the value:

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="NServiceBus.Persistence.Sql.Sagas.NewtonsoftJsonSupported" Value="false" Trim="true" />
</ItemGroup>
```

A JIT application can also call `AppContext.SetSwitch` before it creates the endpoint.

The property carries `[FeatureSwitchDefinition]` and `[FeatureGuard]` for `RequiresUnreferencedCode` and `RequiresDynamicCode`. On the saga path, every Newtonsoft.Json object is created inside a check of the switch, or inside a member or class that carries both attributes, such as `NewtonsoftSagaDataSerializer`. When the switch is `false` in a trimmed publish, ILLink removes the guarded code and reports no Newtonsoft.Json warnings for the saga path. When the switch is unset, ILLink keeps the guarded code and reports its warnings. `Newtonsoft.Json.dll` stays in the published output in both cases, because other members of the package, including public APIs, still reference Newtonsoft.Json types. Rooting the whole package keeps the assembly at full size.

| Application | System.Text.Json reflection | Switch | Behavior |
|---|---|---|---|
| JIT | enabled | unset | Newtonsoft.Json sagas behave as in released versions. Sagas that choose System.Text.Json use the default options or the user's options. |
| Trimmed or Native AOT | disabled | unset | Sagas that choose System.Text.Json need options with type information, or startup fails. Newtonsoft.Json sagas run, and the publish reports Newtonsoft.Json warnings. Reading a `SystemTextJson` row without type information fails. |
| Trimmed or Native AOT | disabled | `false` | The Newtonsoft.Json saga code is trimmed. Startup fails for Newtonsoft.Json sagas, and reading a `NewtonsoftJson` row fails. |

`RuntimeSagaInfo` reads the file version of the saga data assembly through `StaticVersions`, which uses `Assembly.Location`. That path is empty in Native AOT and single-file applications. There, an endpoint with a saga fails at startup before the behavior in the table applies. The `TrimmabilityWarnings` approval test records this warning (IL3000) next to the two Oracle warnings (IL2075).

### Transitional correlation property

`GetPropertyAccessor` reads the transitional correlation property through reflection, and suppresses IL2070. `SagaMetadata.Create<TSaga, TSagaData>` in NServiceBus annotates `TSagaData` with `PublicConstructors | PublicProperties`. Source-generated saga registration calls it with concrete types, so trimming keeps public properties. Assembly scanning, `AddSaga<TSaga>` and `SagaMetadata.Create<TSaga>` call it through reflection under `RequiresUnreferencedCode`, which gives no such guarantee. When trimming removed the property, startup fails with a message that the transitional correlation property must be public. No trimmed publish has verified the reflection-based registrations.

### Startup diagnostics

`SagaDiagnostics` writes the `NServiceBus.Persistence.Sql.Sagas` startup diagnostics section. Its `SystemTextJson` member appears only when the endpoint configures System.Text.Json options, an endpoint default or a per-saga setting, when a hosted saga takes its format from the attribute, or when the switch is `false`. It lists `CustomOptions`, `TypeInfoResolver` (`Reflection`, `Custom` or `None`), `ReflectionEnabledByDefault`, `NewtonsoftJsonSupported`, `EndpointDefault`, and per saga `Saga`, `NewInstances` and `Source`. NServiceBus 10.2.10 serializes the section with reflection. When reflection is disabled, it logs the failure and drops the section.

### Open follow-ups

These parts wait, directly or through the publish-and-run test, for NServiceBus changes that are not in NServiceBus 10.2.10, the version that this package references:

- Typed startup diagnostics through `AddStartupDiagnosticsSection<T>` with a source-generated context, so the section survives disabled reflection. This needs [Particular/NServiceBus#7882](https://github.com/Particular/NServiceBus/pull/7882).
- A trimmed and Native AOT publish-and-run test of the saga path: a packed package, assembly scanning disabled, `AddSaga<T>`, a `JsonSerializerContext`, the transitional correlation property, and Save, Get, Update and Complete against a real database, with trimming warnings as errors. This needs [#7918](https://github.com/Particular/NServiceBus/pull/7918), [#7929](https://github.com/Particular/NServiceBus/pull/7929), [#7953](https://github.com/Particular/NServiceBus/pull/7953), [#8008](https://github.com/Particular/NServiceBus/pull/8008), [#8009](https://github.com/Particular/NServiceBus/pull/8009) and #7882 in a released NServiceBus package. Native AOT also needs `StaticVersions` to stop using `Assembly.Location`, and Oracle needs a change to its `BindByName` reflection.
- Build targets that set the switch to `false` by default for trimmed and Native AOT executables, with an MSBuild property that overrides it. This follows the publish-and-run test.
- `IsTrimmable` and `IsAotCompatible` on the package. This follows the publish-and-run test and the work outside the saga path: Oracle parameter binding, `StaticVersions`, dialect activation and the other startup diagnostics.

## Tests

- `SagaDataFormatMarkerTests`: the marker grammar and its evaluation.
- `SagaPersisterTests_SystemTextJson`: dispatch, marker transitions, concurrency conflicts, and parallel writers on every engine.
- `SystemTextJsonRollbackSubsetTests`: System.Text.Json output read with the Newtonsoft.Json settings of released versions.
- `SqlPersistence.CompatibilityTests` with `SqlPersistence.CompatibilityHarness`: rows shared with the released 9.0.8 and 9.1.1 packages on every engine.
- `SqlPersistence.ReflectionDisabledTests`: the System.Text.Json path in a process with reflection-based serialization disabled.
- `TrimmabilityWarnings`: the trimming and AOT analyzer warnings that remain in the package.
