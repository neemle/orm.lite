# Generator diagnostics

[Documentation](README.md)

Find the code from your build output in the section for the affected feature.

[Entity mapping](#entity-mapping) · [Soft delete](#soft-delete) · [Indexes](#indexes) · [Migrations](#migrations) · [Provider capabilities](#provider-capabilities) · [Build configuration](#build-configuration) · [Generator failures](#generator-failures)

## Entity mapping

`ORMLITE023` also refuses a collection navigation the generated code cannot load. A property that names its inverse key
with `[Reference]` and is a `List<T>`, `IList<T>` or `IReadOnlyList<T>` of a type that is not a `[Table]` entity (a plain
class, a primitive), or is any other generic enumerable (`ICollection<T>`, `IEnumerable<T>`, `HashSet<T>`), is refused, and
so is a list of a `[View]` type with or without `[Reference]`, and a list of a `[SingleTable]` root or `[Variant]` type
(its generated code never compiled; the message then offers `[JsonColumn]` or `[NotAColumn]`, not `[Table]`). A to-one
`[Reference]` to an entity that itself implements `IEnumerable<T>` (a `[Table]` entity, a family root or variant) is not a
collection and is not refused. The message names the entity, the property, the element type
and the way out (`[Table]` on the element, a `[JsonColumn]` (see [build properties](build-properties.md#json-columns)), or `[NotAColumn]`); the property is left out of the model,
so no loader is generated and the generated code compiles. A list of a plain class without `[Reference]` stays
`ORMLITE001`.

| Code | Severity | Meaning |
| --- | --- | --- |
| `ORMLITE001` | Error | OrmGenerator has no column mapping for a property's CLR type; the message names the supported types, Jsonb and `[NotAColumn]` as the ways out, and adds a sentence when the property is a key (no keyed api) or a required member (the entity cannot be built from a row). Before this refusal the type switch fell back to a text column, so an unmapped type compiled and ran as text. |
| `ORMLITE022` | Error | An entity declares more than one key property and none has an Order; no keyed get, update or delete is built. Number the parts with `[Key(Order = n)]` to declare one composite key. |
| `ORMLITE023` | Error | A property the generated code cannot read, assign or populate (accessor, init, required), or a `[Key]` property it would skip silently (get-only, set-only, not public); such a key counts as a lost key and the keyed get, update and delete are withheld; or two properties of a `[Table]` or `[View]` entity on one column (names compared ignoring case), which is reported at each of them with the column and the other properties named, because the generated descriptor would list the column twice, and the module initializer of such a table fails when the assembly loads (a property inherited from a base class of another compilation is reported at the entity). Give one its own column with `[Column]` or mark it `[NotAColumn]`. It also refuses a collection navigation the generated code cannot load (ORML-178): a `[Reference]` property that is a list of a type that is not a `[Table]` entity, a `[Reference]` property of a collection shape other than `List<T>`, `IList<T>` or `IReadOnlyList<T>`, and a list of a `[View]` type with or without `[Reference]`; see the paragraph above this table. |
| `ORMLITE024` | Error | An entity type the generated code cannot build: static, abstract, no usable ctor, or more than one usable constructor that can be called without arguments and no parameterless one (`new T()` binds the parameterless constructor, otherwise the only one callable without arguments; a set of several, an optional-parameter and a `params` constructor among them, is refused rather than ranked). |
| `ORMLITE025` | Error | An entity the generated code cannot name (generic, file-local, unreachable). |
| `ORMLITE026` | Error | A relation, collection or many-to-many navigation cannot be loaded: its foreign key or inverse key is not a mapped property, is of a type that does not fit the key it points at, or the entity on either side has no key, has a composite key or is a view; the diagnostic names the navigation and the reason, and no `Load<Navigation>Async` is generated. |
| `ORMLITE027` | Error | Two entities with Managed = true map the same table name; the generated baseline would create the table twice. Each is reported and names the others. |
| `ORMLITE034` | Error | An entity name (table, view, column, index, join table) is over a provider byte limit. |
| `ORMLITE040` | Error | A composite key declaration is not supported: a key part has no Order or repeats one, the Orders are not 1 to n, a part is nullable or not a Guid, string, int or long (an enum is refused too), there are more than 4 parts, or the only key has an Order above 1. The diagnostic names the entity and the reason; no keyed get, update or delete is built. |
| `ORMLITE041` | Error | `[DatabaseGenerated]` is not on the sole non-nullable int or long key of a table (or marks a view, several properties, a non-key, or a property that is not a column, such as one with `[NotAColumn]` or an indexer); the key is written as an ordinary key. |
| `ORMLITE042` | Error | `[Version]` is not on one non-nullable long property that is not a key (or marks a view, several properties, or a property that is not a column, such as one with `[NotAColumn]` or an indexer); the property is written as an ordinary column. |
| `ORMLITE043` | Error | A `GraphSave.SaveAsync` call saves an entity with a `[DatabaseGenerated]` key or a `[Version]`, declared on the entity or inherited from a base class: a graph writes the key it is given and checks no version. Such an entity has no graph binding, so the call would be refused at run time with `GraphSaveError.UnsupportedMapping`; save it with its generated `InsertAsync` or `UpdateAsync`. The same holds for an `OrphanCollections.BeginAsync` call whose parent or child is such an entity: a replacement writes the keys it is given and checks no version, neither entity has an orphan binding, and the call would be refused at run time with `OrphanError.UnsupportedMapping`. A call whose entity is a type parameter is checked at run time only. |
| `ORMLITE050` | Error | An `[Embedded(prefix)]` property cannot be flattened: it is also `[JsonColumn]` (a property is either embedded or one JSON column; keep one of the two attributes), the prefix is empty, its type is generic or not a concrete class with a parameterless constructor, no such constructor can be called from the entity's assembly (a `protected internal` constructor of a class in another assembly, unless a public one that takes only optional parameters is there too), the class has more than one constructor that can be called without arguments and no parameterless one, a `required` member of the class is no public scalar property (and no `[SetsRequiredMembers]` constructor sets it), or a leaf is not a scalar column (embedding is one level), carries an ORM attribute other than `[Column]`, `[Numeric]` or `[NotAColumn]`, or cannot be read and assigned from the entity's assembly. See [Embedded value objects](entities.md#embedded-value-objects). |
| `ORMLITE051` | Error | An embedded leaf column (`prefix_leaf`) has the name of another mapped column of the entity (names compared ignoring case); every property that shares it is named. On a single-table family member the clash is reported once for the family, as `ORMLITE052`. |
| `ORMLITE052` | Error | A single-table family is not closed or not unambiguous: the `[SingleTable]` root is not abstract, a `[Variant]` is not sealed or does not derive directly from a root, two variants share a discriminator value, a name the family's one table is read or written under is used twice (the family's columns, the read aliases of the root's calculated fields and the discriminator share one name space, compared case-insensitively; a calculated alias that repeats a column of a family member is reported here once, not as `ORMLITE023`, and an embedded leaf that repeats one once, not as `ORMLITE051`), two variants declare one property name on different columns, or a root or variant is also a `[Table]` or `[View]`. See [Single-table inheritance](entities.md#single-table-inheritance). |
| `ORMLITE053` | Error | An `[ExternalMapping]` cannot be honoured: the marker is not a top-level, non-generic, non-file-local static partial class (it receives the generated repository from another file, and another file cannot extend a `file` class); the mapping names no model type, or an empty table or column name; the model or its parameterless constructor cannot be reached from the mapping's assembly, or the model has more than one constructor that can be called without arguments and no parameterless one; the marker class has the name of a member it receives (`Table`, `Descriptor`, `Map`, `Values`, `Column`, `Query`, `InsertAsync`, `UpdateAsync`, `GetAsync` or `DeleteAsync`); two `[ExternalColumn]`s name one column (names compared ignoring case; every property that shares it is named); an `[ExternalColumn]` names no public get/set (or init) property of the model, or names one twice; or a property of the model carries an ORM attribute. A model mapped by two markers, or a model that carries an ORM attribute of its own (`[Table]`, `[Index]`, `[SoftDelete]` or any other) while it is mapped externally, is also refused, and every location is named. The mapping then emits nothing: the marker receives no repository members and no repository is generated from it. A `[Table]` or `[View]` model keeps the repository its own attribute generates; a model whose only ORM attributes are others (`[Index]`, `[SoftDelete]`, ...) gets no repository at all. See [External mapping](entities.md#external-mapping). |
| `ORMLITE054` | Error | An `[Index]` is on an `[Embedded]` property or on a property of an embedded class, where it would not be read; name the leaf as `Container.Leaf` in an `[Index]` on the entity instead. See [Embedded value objects](entities.md#embedded-value-objects). |
| `ORMLITE055` | Error | A single-table family is combined with what it does not support. A variant only adds members: an instance property or field it declares with a name that the root or a base of the root already has and the variant can see (mapped or not; a private root member, or an internal one of another assembly, is not hidden), with `new` or as a field, is refused, with the message "declares '<member>' again, which its root '<Root>' already maps or declares"; an `override` of a root virtual or abstract property keeps the root's mapping, and one that maps it otherwise (an override whose own attributes map a root column differently from the root, `[NotAColumn]` over a root column, or a column where the root maps none; an override that repeats the root's mapping exactly is accepted) or that overrides a root navigation or embedded property is refused. A plain `override` (no ORM attribute) of a root `[NotAColumn]` or `[CalculatedLower]` property keeps the root's mapping (no column, or the root's calculated field) and is accepted; an override that maps such a member with an attribute of its own (`[Column]`, for example) is refused. Also refused: `[SoftDelete]` on the root or a variant, a `[ForeignKey]` or a one-to-one on a family member (reported on the class that declares it), and a `[ManyToMany]`, an `[Index]`, a `[Key]` or a `[CalculatedLower]` field declared on a variant (declare it on the root). A `[Version]` declared on a variant's own property is refused with "declares the [Version] '<member>' of its own" (a row version belongs to every row of the family's one table: declare `[Version]` on the root, or, where the root already has its `[Version]`, remove the variant's); a `[Key, DatabaseGenerated]` property of a variant's own is refused with the own-key sentence, which then says "marked [DatabaseGenerated]" and names the remedy (declare `[Key, DatabaseGenerated]` on the root, or drop both). The refused mark itself adds no `ORMLITE041` or `ORMLITE042` for the variant or for the root's copy of its column, so a variant's own `[Version]` or `[Key, DatabaseGenerated]` on a root with no key of its own, and a variant's own `[Version]` beside the root's, give the `ORMLITE055` alone. What else the declaration breaks is reported as on any entity: a variant's own key beside the root's key adds `ORMLITE022` on the root and on the variant (two keys, none numbered), and with the root's key generated as well, `ORMLITE041` on both; an `override` of a root `[NotAColumn]` member that carries `[Version]` adds `ORMLITE042`, and one that carries `[Key, DatabaseGenerated]` adds `ORMLITE041`. A `[DatabaseGenerated]` on a variant's own non-key property is the generic `ORMLITE041`, reported once. References, collections and a root many-to-many stay supported. See [Single-table inheritance](entities.md#single-table-inheritance). |
| `ORMLITE056` | Error | A `[JsonColumn]` property holds a single value: a number, `bool`, `char`, `string`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan` or `Guid`, nullable or not. A JSON column holds a JSON document, and a single value of such a type belongs in a plain column, so the build refuses it, nullable or not. The message names the property and its type. Remove `[JsonColumn]` to store the value in a plain column, or wrap it in a record. A record, a class, a struct, a list, a dictionary, an enum and a `JsonLiteValue` are accepted, each also nullable. |

## Soft delete

| Code | Severity | Meaning |
| --- | --- | --- |
| `ORMLITE002` | Error | A `[SoftDelete]` entity names a soft-delete column that is missing, is not System.DateTime?, or is excluded from the column set. |
| `ORMLITE007` | Error | A `[SoftDelete]` entity has no usable tenant: Tenant names no mapped property, a property that is not System.Guid or one that is a nullable System.Guid?, and Tenant = Platform is not declared; the diagnostic names the entity and the Tenant value. |
| `ORMLITE008` | Error | A `[SoftDelete]` entity does not have exactly one non-nullable System.Guid key property (none, a composite key, or a non-Guid or nullable key); the diagnostic names the entity. |
| `ORMLITE009` | Error | A `[SoftDelete]` Unversioned list names a property that is not a mapped column of the entity; the diagnostic names the entity and the name. |
| `ORMLITE010` | Error | A `[SoftDelete]` Label or Owners names a property that is not a mapped column of the entity; the diagnostic names the entity, the argument and the name. |
| `ORMLITE011` | Error | A `[SoftDelete]` Label names a mapped property that is not System.String; the diagnostic names the entity and the property. |
| `ORMLITE012` | Error | A `[SoftDelete]` Pinned or StatusColumns names a property that is not a mapped column of the entity; the diagnostic names the entity, the argument and the name. |
| `ORMLITE013` | Error | A `[SoftDelete]` StatusColumns names a column that is also in Pinned; the diagnostic names the entity and the property. |

## Indexes

| Code | Severity | Meaning |
| --- | --- | --- |
| `ORMLITE004` | Error | An `[Index]` declares LiveOnly on an entity that is not `[SoftDelete]` or on an index that is not Unique; the diagnostic names the entity and the index. |
| `ORMLITE005` | Error | An `[Index]` declares an explicit Name that is also the name of another index of the same entity. |
| `ORMLITE020` | Error | An `[Index]` declaration is not valid: a term or Where condition cannot be read (a number beyond 64 bits and a decimal number are named as such), names a column that is not a property or column of the entity, repeats a column, applies COLLATE or LOWER to a non-text column, or an `[Index]` on a property carries terms; the diagnostic names the entity, the index and the reason. |
| `ORMLITE021` | Error | Two indexes of one entity share a name but differ in columns, order, collation, uniqueness or predicate; only one would be created. |

## Migrations

| Code | Severity | Meaning |
| --- | --- | --- |
| `ORMLITE003` | Error | An Irreversible `[Migration]` overrides Down; an irreversible migration has no down, so the entry is emitted without one. |
| `ORMLITE006` | Error | A `[Migration]` declares a Reversibility value that is not a named member of Neemle.OrmLite.Reversibility (default, (Reversibility)0 or any unnamed number); the migration is refused and not emitted. |
| `ORMLITE017` | Warning | A `[Migration]` declares Reversible without a Down override while its Up holds an operation with no automatic inverse, or declares Irreversible while every operation of its Up has one; found by a syntactic scan of Up. |
| `ORMLITE028` | Error | Two `[Migration]` classes declare the same version (the primary key of schema_migrations); each is reported and none is emitted. |
| `ORMLITE029` | Error | A `[Migration]` declares an empty or blank version; the migration is reported and not emitted. |
| `ORMLITE030` | Error | A `[Migration]` class cannot be built by the generated code: it is static, abstract, generic, not reachable, does not derive from Neemle.OrmLite.Migration or has no public parameterless constructor; the migration is reported and not emitted. |

## Provider capabilities

| Code | Severity | Meaning |
| --- | --- | --- |
| `ORMLITE015` | Error | An entity declaration (a LiveOnly index, a Jsonb or `[JsonColumn]` property, `[SoftDelete]` or a declared index) needs a capability that a provider named in OrmLiteProviders declares as None in its capability manifest; the diagnostic names the entity, the declaration, the capability and the provider. |
| `ORMLITE016` | Error | A call of a member marked `[RequiresCapability]`, or of a MigrationBuilder, IndexTerm or DDL helper member that needs a capability (listed in BuilderCapabilities; the `CreateIndex` and `CreateUniqueIndex` overloads that take `IndexCondition` values need `PartialIndex`, a call of `IndexMethod.Inverted` needs `InvertedIndex`, and `IndexTerm.JsonKeyOf` needs `IndexExpression` and `JsonDocument`, and `TypedJsonKeyIndex` when its order is a constant Number or Boolean; `ColumnValue.Decimal` needs `ExactDecimal`, `ColumnValue.JsonKeyValue` needs `JsonDocument` and `ColumnValue.NewUuid` needs `GeneratedUuid`), needs a capability that a provider named in OrmLiteProviders declares as None in its capability manifest; the diagnostic names the member, the capability and the provider. |
| `ORMLITE019` | Warning | A provider named in OrmLiteProviders has no ormlite.capabilities.`<provider>`.txt additional file, so no declaration is checked against it. |

## Build configuration

| Code | Severity | Meaning |
| --- | --- | --- |
| `ORMLITE014` | Error | The OrmLiteDefaultTenant build property is set to a value that is not a C# identifier; the value names the tenant property a `[SoftDelete]` entity carries when it declares no Tenant, and a bad value is refused rather than replaced by the library default. |
| `ORMLITE032` | Error | Use a lowercase `prefix.name` for `OrmLiteActorSetting`. See [Build properties](build-properties.md#postgresql-actor-setting). |
| `ORMLITE033` | Warning | The actor setting initializer is generated for C# projects. See [Build properties](build-properties.md#postgresql-actor-setting). |

`ORMLITE044` and `ORMLITE045` are retired: they reported a `[JsonColumn]` property with no codec bound, or with a bad
`OrmLiteJsonCodec`, and the codec is now Neemle.JsonLite's, so there is nothing to bind. The ids are not reused. A
`[JsonColumn]` type JsonLite cannot write is JsonLite's own `JSONLITE` build error (see
[JSON columns](build-properties.md#json-columns)).

## Generator failures

| Code | Severity | Meaning |
| --- | --- | --- |
| `ORMLITE031` | Error | A generator failed with an exception on this input; the diagnostic names the generator and the exception (a defect of the generator, not of the declarations). |
