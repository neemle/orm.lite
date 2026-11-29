# Entities and mapping

[Documentation](README.md)

## Declare a table

Mark a class or record with `[Table]` and identify its key with `[Key]`.

```csharp
using System;
using Neemle.OrmLite;

[Table("notes")]
public sealed class Note
{
    [Key] public Guid Id { get; set; }
    public string Title { get; init; } = "";

    [CalculatedLower(nameof(Title))]
    public string LowerTitle { get; set; } = "";
}
```

The [SQLite quickstart](quickstart.md) shows how to open the database and use the generated API.

## Calculated read fields

`[CalculatedLower(nameof(Title))]` maps `LowerTitle` to the database's `lower(title)` result.
Include `Note` in your normal generated schema/migration setup, then pass the composed context:

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

public static class NoteExample
{
    public static async Task<List<Note>> ReadAsync(OrmContext db)
    {
        await NoteOrm.InsertAsync(db, new Note { Id = Guid.NewGuid(), Title = "MiXeD" });
        // The inserted note's LowerTitle is "mixed" in the returned list.
        return await NoteOrm.Query(db).ToListAsync();
    }
}
```

- Generated full-entity list, keyed and relation readers populate the value in the existing read;
  no extra query is needed. Values assigned by the caller are ignored by generated inserts and updates.
- `Lower` is the only supported calculation. Its source must be a physical CLR `string` property on
  the same model. A nullable source requires a nullable calculated property; SQL `NULL` stays `null`.
  Non-ASCII case conversion follows the provider and can differ between PostgreSQL and SQLite.
- An optional `[Column("lower_alias")]` sets a distinct, nonempty read alias. Calculated fields add no
  physical column, write value or persisted-history value and cannot be keys, index terms or `NotAColumn`.
- `Redact` or `RedactWhen` on the source refuses a full-entity calculated read before SQL executes,
  including conditional masks. The calculated value cannot reveal masked input.
- Filtering, ordering, grouping and custom projection of a calculated property are unsupported;
  physical-column translation refuses it. Raw/custom readers must supply the computed value and alias
  expected by the mapper. Stored generated columns, raw SQL expressions and chained calculations are unsupported.

### Runnable calculated-field cases

The [public demo](../examples/calculated/README.md#build-private-packages) builds private packages from this
checkout. Its instructions run the same cases with [JIT](../examples/calculated/README.md#run-with-jit) or
[NativeAOT](../examples/calculated/README.md#run-the-same-cases-with-nativeaot) on SQLite and PostgreSQL.

- [ReadCases.cs](../examples/calculated/ReadCases.cs): full and keyed reads, nullable/empty text, and valid
  physical-column filtering, ordering and custom projection.
- [RelationCases.cs](../examples/calculated/RelationCases.cs): reference, collection and many-to-many reads.
- [BoundaryCases.cs](../examples/calculated/BoundaryCases.cs): ignored caller-assigned values and exclusion
  from physical metadata, generated DDL and the actual database schema.
- [RefusalCases.cs](../examples/calculated/RefusalCases.cs): calculated-property filter/order/projection
  refusals and direct/conditional source redaction, with no SQL execution.

## Generated API

| Generated type | What it contains |
| --- | --- |
| `<Entity>Orm` | Entity descriptor, typed mapper, CRUD methods, and `Query`. The runtime builds statement nodes from the descriptor. |
| `<AssemblyName>Schema` | Entity descriptors for the assembly. |
| `<AssemblyName>Migrations` | Baseline, indexes, index reconciliation, history triggers, and user migrations in `Contributions`. |

Apply schema changes with `db.MigrateAsync()`. See [Migrations](migrations.md) for versions, transactions,
and rollback.

## Keys, versions and lifecycle hooks

The generated `InsertAsync`, `UpdateAsync`, `GetAsync` and `DeleteAsync` follow what the entity declares. Each
declaration is the plain form a driver supports directly; anything else is a generator error and the generated code is
written as if the declaration were absent. The [demo](../demo/EntityWrites.cs) runs all four on SQLite and PostgreSQL
(chapters 17a to 17d).

| Declaration | Generated behaviour |
| --- | --- |
| `[Key(Order = 1)]` ... `[Key(Order = n)]` on 2 to 4 non-nullable `Guid`, `string`, `int` or `long` properties | One composite key. `GetAsync(db, part1, ..., partN)` returns the row or null; `UpdateAsync(db, e)` and `DeleteAsync(db, part1, ..., partN)` match every part with AND and return the affected row count (no extra read). The baseline creates one `PRIMARY KEY (part1, ..., partN)`, each part `NOT NULL`; a duplicate key fails with the driver's own constraint error. A composite key takes part in no navigation, foreign key, graph or save: such a declaration is refused (`ORMLITE026`, `UnsupportedKey`). An invalid declaration (a missing or repeated Order, a nullable part, another type such as an enum, more than 4 parts, or a single key numbered above 1) is `ORMLITE040`, and no keyed get, update or delete is generated for it; several `[Key]` without any Order stay `ORMLITE022`. A descriptor built by hand declares the key with `EntityDescriptor.CompositeKey(...)`, which must name every key property exactly once: an unknown, missing or repeated name, or an empty list, throws `InvalidOperationException` from every keyed statement (the single-key get, delete and generated insert included) before any SQL. |
| `[Key, DatabaseGenerated]` on the sole non-nullable `int` or `long` key | The database produces the key: PostgreSQL `GENERATED BY DEFAULT AS IDENTITY`, SQLite `INTEGER PRIMARY KEY AUTOINCREMENT`, so a key is never handed out again after its row is deleted. An `int` key stays in the `int` range: past it the insert itself fails (PostgreSQL's identity is an `integer`; SQLite gets a `CHECK`), and no row is written. `InsertAsync` leaves the key out, runs `INSERT ... RETURNING` and sets the produced key on the entity; when the database returns no row (a trigger suppressed the insert) it throws `InvalidOperationException` and the entity keeps its key. Get, update and delete by that key then address the row. A graph save of such an entity is refused: `ORMLITE043` at a `GraphSave.SaveAsync` call, `GraphSaveError.UnsupportedMapping` at run time. It gets no orphan-collection binding either (`ORMLITE043` at an `OrphanCollections.BeginAsync` call with it as parent or child), and a graph-save or orphan binding registered through the public API for such a descriptor (or for one that declares the generated key later) is refused with `UnsupportedMapping`. `Query().InsertManyAsync(...)` and `Query().UpsertAsync(...)` refuse a row that names the key (with a value or `WithNow`), and `Query().Set(...)` (and the other `Set` forms, an `UpsertSet` included) refuses an assignment to it: each throws `ArgumentException` naming the entity and the key column before any SQL, so nothing is written, on PostgreSQL and SQLite alike. A row that leaves the key out is written and the database numbers it (the key is not read back on these paths). A row that names no column is inserted with DEFAULT VALUES; several such rows in one call, or an upsert of one, throw InvalidOperationException before any SQL, on both providers. Raw SQL is outside the ORM: an explicit key written that way does not advance PostgreSQL's identity, so a later generated insert can fail on a duplicate key. A mark on a property that is not a column (for example `[NotAColumn]`, or an indexer) and anything else is `ORMLITE041`. |
| `[Version]` on one non-nullable `long` that is not a key | Optimistic concurrency. `InsertAsync` writes 1 and sets it on the entity. `UpdateAsync` runs `SET ..., version = version + 1 WHERE key = @k AND version = @v` and, on success, sets the next version on the entity. `DeleteAsync(db, key, version)` matches the version too (a soft delete also advances it). When no row matches, the row was changed or removed since it was read: the call throws `OptimisticConcurrencyException` and nothing is written; there is no probe and no retry. A version at `long.MaxValue` cannot advance: the update and the soft delete throw `InvalidOperationException` before any SQL. The row forms keep the contract: `OrmExec.UpdateAsync` of a versioned descriptor throws `OptimisticConcurrencyException` when no row matched, and `OrmExec.DeleteAsync` by a key alone refuses a versioned descriptor (delete it with its version). A graph save of a versioned entity is refused (`ORMLITE043` at the call, `UnsupportedMapping` at run time), and so is an orphan-collection replacement of it (`ORMLITE043` at an `OrphanCollections.BeginAsync` call with it as parent or child): it gets no orphan binding, and one registered through the public API is refused with `UnsupportedMapping`. `InsertManyAsync`, `Query().UpsertAsync(...)`, `Query().Set(...).UpdateAsync()`, `Query().DeleteAsync()` and raw SQL do not check or advance the version. A mark on a property that is not a column (for example `[NotAColumn]`, or an indexer) and anything else is `ORMLITE042`. |
| `db.Subscribe(IEntitySubscriber<T>)` | Lifecycle hooks around the generated insert, update and delete of `T` on that context, in registration order (typed, no reflection, NativeAOT-safe). `Before*` hooks run before any SQL: they may change the entity (the change is what is written), and an exception from one aborts the call with nothing sent. `After*` hooks run once the database acknowledged the write: an exception from one reaches the caller, and the write has already happened (inside your unit of work it is not committed yet). Delete hooks receive a read-only copy of the key values in key order, since a delete takes a key; a hook cannot change the row the delete removes. Each write runs the subscribers registered when it starts: one registered by a hook takes part from the next write, so it never gets the `After*` hook of a write whose `Before*` hook it missed. Bulk writes, `Query` set and delete, graph save and raw SQL run no hooks. |

## JSON columns as typed properties

A property of any type (a record, a class, a struct, a list, a dictionary, each also nullable) is stored as a JSON
column when it is marked `[JsonColumn]`. The column is the provider's JSON type, `jsonb` on PostgreSQL and JSON text
on SQLite, exactly as for a `Jsonb` property; only the C# side is typed. Orm.Lite has no JSON serializer of its own:
the generated code calls the static codec the [`OrmLiteJsonCodec`](build-properties.md#json-codec) build property
names, a class with `string Write<T>(T value)` and `T Read<T>(string json)`.

```csharp
public sealed record Preferences(string Theme, int Size, IReadOnlyList<string> Tags);

[Table("settings")]
public sealed class Setting
{
    [Key] public Guid Id { get; set; }

    [JsonColumn] public Preferences Prefs { get; set; } = new("light", 1, []);

    [JsonColumn] public List<string>? Labels { get; set; }
}
```

```xml
<PropertyGroup>
  <OrmLiteJsonCodec>MyApp.Json.DbJson</OrmLiteJsonCodec>
</PropertyGroup>
```

- The row mapper reads the column with `DbJson.Read<T>(text)`; the generated insert and update write
  `DbJson.Write<T>(value)` as a JSON document. A null value of a nullable property is SQL `NULL`, never the JSON
  `null`.
- A typed value given to `Row<T>.With` (for `InsertManyAsync` and `UpsertAsync`) or to `Query().Set` and
  `SetCoalesce` is written through the same codec. A `Jsonb` is written as it is; a value of any other type throws
  `ArgumentException` naming the property type.
- The database sees a JSON document, as it does for a `Jsonb` property, so everything that works on a JSON column
  works here: `SetJsonMerge` and the other JSON assignments, the row history (writing the same document again records
  no change, as for a `Jsonb`), and the query helpers `Db.JsonKeyEquals`, `Db.JsonHasKey`, `Db.JsonArrayContainsString`
  and `Db.JsonArrayContainsAny`, which take a `[JsonColumn]` property as their first argument and refuse a column that
  is not JSON with `NotSupportedException`.
- Without the binding, a `[JsonColumn]` property is [`ORMLITE044`](generator-diagnostics.md#build-configuration); a
  binding that names no usable codec is `ORMLITE045`. There is no reflection fallback: until the binding is fixed the
  entity's row mapper and values throw `NotSupportedException` rather than lose a column.
- `Jsonb` properties are unchanged and need no binding.

[Neemle.JsonLite](https://github.com/neemle/json.lite) has a codec of this shape, `Neemle.JsonLite.JsonCodec`, and
generates the reader and writer of each type at build time. Name the attribute as one of its roots and it generates
the codec of every `[JsonColumn]` property type, without either library referencing the other:

```xml
<PropertyGroup>
  <OrmLiteJsonCodec>Neemle.JsonLite.JsonCodec</OrmLiteJsonCodec>
  <JsonLiteRootAttributes>Neemle.OrmLite.JsonColumnAttribute</JsonLiteRootAttributes>
</PropertyGroup>
```

The [demo](../demo/README.md#typed-json-columns) binds a small codec of its own built on System.Text.Json source
generation.

## Column and entity rules

- A column is a public instance property with an accessible getter and an accessible setter or init accessor.
  The generator supports `required` and init-only properties.
- A private setter or unusable key produces [`ORMLITE023`](generator-diagnostics.md#entity-mapping).
  Indexers are excluded. A type the generator cannot construct produces `ORMLITE024`.
- Navigation keys must map to compatible columns. Only one managed entity may map a given table.
- Set [`OrmLiteProviders`](build-properties.md#provider-capability-checks) to validate declarations and calls
  against the providers you target.

For a complete example of navigation properties and foreign keys, see [Relations](relations.md).

For more models, see the [demo entities](../demo/Tracker/) and [generator diagnostics](generator-diagnostics.md).
