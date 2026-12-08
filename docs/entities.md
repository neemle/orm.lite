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

## Embedded value objects

`[Embedded(prefix)]` on a property of a plain class flattens that class into the entity's own table: each public scalar
property of the class becomes the column `prefix_leaf` (one level; the leaf's `[Column]` name is used as `leaf`). Two
properties of the same class with different prefixes stay distinct.

```csharp
public sealed class Address { public string Street { get; set; } = ""; public string? City { get; set; } }

[Table("orders")]
public sealed class Order
{
    [Key] public Guid Id { get; set; }
    [Embedded("ship")] public Address Shipping { get; set; } = new();   // ship_street, ship_city
    [Embedded("bill")] public Address? Billing { get; set; }            // bill_street, bill_city (nullable)
}

var kyiv = await OrderOrm.Query(db).Where(o => o.Shipping.City == "Kyiv").ToListAsync();
```

For a nullable container (`Address?`), a null object writes every leaf NULL, and a row whose leaves are all NULL reads
back as null: a present object whose leaves are all null is not told apart from an absent one. A non-nullable container
(`Address`) is always present: a row with all-NULL leaves reads back as an object with null leaves, and writing an
entity whose non-nullable container holds null throws an `ArgumentException` that names the property. Insert, update, get and query lambdas (`o.Shipping.City`)
use the same flattened columns, built by generated code without reflection.

To index a leaf, name it as `Container.Leaf` in an `[Index]` on the entity, for example
`[Index("Shipping.City")]` on `Order`; the index covers `ship_city`. An `[Index]` on the embedded property itself, or on
a property of the embedded class, is refused (`ORMLITE054`): the class has no table of its own and the property maps
several columns. The embedded class must be a non-generic concrete class with a parameterless constructor that the
entity's assembly can call (a `protected internal` constructor of a class in another assembly is refused, and so is a
leaf accessor the entity's assembly cannot reach; such a constructor does not hide an accessible one that takes only
optional parameters, which is then the one called; two or more constructors callable without arguments with no
parameterless one are refused, as `new` would not know which to call), and each of its `required` members must be a public scalar property
(or the constructor called carries `[SetsRequiredMembers]`). A leaf takes `[Column]` (the part after the prefix) and
`[Numeric]`; `[NotAColumn]` leaves a property of the class out, and any other ORM attribute on a leaf is refused, declared or
inherited through an override (a leaf that overrides a base leaf carrying `[Key]` is refused as if it wrote `[Key]`).
A property is either embedded or a [JSON column](#json-columns-as-typed-properties): one marked both `[Embedded]` and
`[JsonColumn]` is refused (`ORMLITE050`); keep one of the two attributes.
Diagnostics: `ORMLITE050`, `ORMLITE051`, `ORMLITE054`.

## Single-table inheritance

`[SingleTable(table, discriminatorColumn)]` on an abstract root and `[Variant(value)]` on its sealed direct subclasses
store the whole family in one table: the root's columns, every variant's own columns (nullable) and a non-null text
discriminator column. One managed table and one key are created. A root and its variants may be classes or record
classes.

```csharp
[SingleTable("alerts", "kind")] public abstract class Alert { [Key] public Guid Id { get; set; } public string Text { get; set; } = ""; }
[Variant("mail")] public sealed class MailAlert : Alert { public string To { get; set; } = ""; }
[Variant("push")] public sealed class PushAlert : Alert { public int Badge { get; set; } }
```

`AlertOrm` reads and writes the whole family: insert writes the instance's own discriminator, and reading returns the
concrete variant through a generated switch (an unknown discriminator value throws). `MailAlertOrm` and `PushAlertOrm`
work on one variant: their queries (and `CountAsync`) add `WHERE kind = value` before ordering and paging, and their
get, update and delete by key also filter on it, so a variant never reads or changes another variant's row. A variant's
`override` of a root column property is the root's member: it takes the root's column and the root's whole mapping (type,
nullability, `[Numeric]` shape and key). A plain `override` (no ORM attribute) of a root `[NotAColumn]` or
`[CalculatedLower]` property keeps the root's mapping too: no column, or the root's calculated field, which the variant
reads as the root does. Diagnostic: `ORMLITE052` (also for two variants that declare one
property name on different columns, for a root or variant that is also a `[Table]` or `[View]`, and for a name the
family's table is read or written under twice: its columns, the read aliases of the root's calculated fields and the
discriminator share one name space, compared case-insensitively; an embedded leaf that repeats a column of a family
member is reported here once, not as `ORMLITE051`).

A variant is a closed class the generated code can name: not generic, not nested in a generic type, not file-local and not
private or protected. One that is not is refused with `ORMLITE025`, as any entity is, and is left out of its family, so
the one error is what the build reports, unless its columns collide with the family's (a column named like the
discriminator, or one property name on two columns): the family's column name space is judged over every variant, so
`ORMLITE052` is reported as well. A family has no limit on the number of its variants or on the columns of its
variants and root; the generator needs no more stack for a large one than for a small one.

A variant only adds members. Each instance property or field it declares has a name that neither the root nor a base
of the root has where the variant can see it, mapped or not (a private root member, or an internal one of another
assembly, is not hidden by a variant member of its name), or it is an `override` of a root virtual or abstract property that keeps the root's
mapping. Any other member that takes a root name, declared with `new` or as a field, is refused with `ORMLITE055`:
remove it from the variant or give it another name.

A family keeps its navigations: a `[Reference]` on the root (loaded through the root and every variant) or on a
variant, a collection or many-to-many on the root (a collection with no `[Reference]` is keyed `<Root>Id` for every
variant; a variant's own collection keeps its own key), and another entity's reference to the root (the row's own variant comes back) or to a variant (null when
the row is another variant). Refused with `ORMLITE055`: `[SoftDelete]` on the root or a variant, a `[ForeignKey]` or a
one-to-one on a family member (reported where it is declared); a `[ManyToMany]`, an `[Index]` or a `[Key]` that a
variant declares itself (declare it on the root, which owns the table and the key); a `[Version]` or a generated key
(`[Key, DatabaseGenerated]`) that a variant declares itself (a row version and a key belong to every row of the one
table: declare them on the root); a `[CalculatedLower]` field that a
variant declares itself (the root reads every row and has no such field: declare it on the root); a variant member that
takes a root name other than by a plain `override` (see above), and an `override` of a root navigation or embedded
property (an `override` of a scalar root property, the key included, is the root's column and stays supported); and an
`override` that maps a root member otherwise than the root: an override whose own attributes map a root column
differently from the root (an override that repeats the root's mapping exactly is accepted), one marked `[NotAColumn]`
over a root column, or one whose own attributes map as a column what the root leaves out (an override marked
`[NotAColumn]` like its root member is fine, and so is a plain `override` of a root `[NotAColumn]` or
`[CalculatedLower]` property, which keeps the root's mapping). A variant's own `[Key]`, generated key, part of a composite
key or `[Version]` is one `ORMLITE055` and nothing after it: the variant's own properties lose their key marks once it is
reported, so no `ORMLITE022`, `ORMLITE040` or `ORMLITE041` names a second, unrelated cause. A `[DatabaseGenerated]` on a
variant's own property that is not a key is the generic `ORMLITE041`, as it is on any entity.

A family's `[Version]`, its generated key (`[Key, DatabaseGenerated]` on an int or a long) and its composite key
(two to four `[Key(Order = n)]` parts) are declared on the root and apply to every variant. A variant's repository
inserts at version 1;
its update and delete match every key part, its discriminator and the version, and one that matches no row throws
`OptimisticConcurrencyException` and changes nothing, whether the version is stale, the key is absent, or the key belongs
to another variant. A generated key is left out of a variant's insert, which still writes its discriminator, and is set on
the entity from the returned row. Without a `[Version]`, the same key (every part of it) addressed through another variant
reads null, updates nothing and deletes no row, and so does a call with only one correct part.

A variant's query keeps to its rows on every path: its upsert and bulk insert write its discriminator, and an upsert
updates only a conflicting row of its own kind. A bulk insert splits its rows into statements by the parameters each
row binds, the discriminator included, so no statement exceeds the provider's bind-parameter limit; `WhereExists` over a variant and a graph reference to a variant read
only rows of that variant. The root's `Row<T>` writes (upsert, bulk insert) are refused, as such a row names no
variant: write through the variant's query. A family is not a source of a typed join (`JoinError.UnsupportedSource`).

## External mapping

A class you cannot or do not want to annotate is mapped from a static partial class of your own:

```csharp
public sealed class Partner { public Guid Code { get; set; } public string Name { get; set; } = ""; public string Comment { get; set; } = ""; }

[ExternalMapping(typeof(Partner), "partners")]
[ExternalColumn(nameof(Partner.Code), "partner_code", Key = true)]
[ExternalColumn(nameof(Partner.Name), "partner_name")]
public static partial class PartnerMap { }
```

The generator fills the marker `PartnerMap` with the repository: `Table`, `Descriptor`, `Map`, `Values`, `Column`,
`Query`, `InsertAsync`, and with a key `GetAsync`, `UpdateAsync` and `DeleteAsync` (each also with a connection), so
`await PartnerMap.InsertAsync(db, partner)`. Its members forward to `PartnerOrm`, which is emitted with the descriptor and
the baseline exactly as for a `[Table]` class; both share one descriptor. The marker must be a top-level, non-generic
`static partial class` that is not file-local (the generated file extends it from another file), and its members
are internal when the model is internal. Only the listed
properties are mapped; an ORM attribute on a property of the model (`[NotAColumn]`, `[Column]` and the like) is refused
with `ORMLITE053`, since the mapping is declared on the marker alone; an unlisted public property is ignored, unless it is `required` (then the model cannot be built
from a row and the build stops). The model and a constructor callable without arguments must be reachable from the
mapping's assembly; as for an embedded class, an unreachable one does not hide a reachable overload, and two or more
constructors callable without arguments with no parameterless one are refused. Two `[ExternalColumn]`s on one column
(compared ignoring case) are refused naming both properties, and so is a marker named like a member it receives
(`Table`, `Descriptor`, `Map`, `Values`, `Column`, `Query`, `InsertAsync`, `UpdateAsync`, `GetAsync`, `DeleteAsync`). Mapping one model twice, or
mapping it externally while the model itself carries an ORM attribute (`[Table]`, `[Index]`, `[SoftDelete]`,
`[RelationLoadLimits]` or any other), stops the build naming both places. Diagnostic: `ORMLITE053`.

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

A property that overrides another keeps the mapping attributes of the property it overrides, so an unannotated override of
a `[Key]`, `[Column]` or `[Index]` property is still the key, the named column or the index. For each attribute class the
nearest declaration wins and replaces a farther one whole: an override that restates `[Index]` or `[LinkForeignKey]`
replaces the inherited ones instead of adding to them (reflection would merge them). A get-only override of a `[Key]` is
refused (`ORMLITE023`) because the key could not be assigned. A model mapped by `[ExternalMapping]` is held to the
same rule: an ORM attribute its override inherits is refused (`ORMLITE053`) like one written on the override, and an
`[Index]` a leaf of an `[Embedded]` class inherits is refused (`ORMLITE054`) like one it declares. A property left out with
`[NotAColumn]` (on the override too) is never the key a link or navigation targets: when no property is a mapped `[Key]`
or `Id`, the target is the default `id` column of type `Guid`. The same default applies to an entity whose only `[Key]` is on a navigation, a collection or an
`[Embedded]` property (none of them is a column), so a link to it joins on `id`; a `[Key]` on a `[JsonColumn]` property is a
column and is the target.

## Constraint violations

A statement the library runs that breaks a unique, foreign key, check or not-null constraint throws one exception on
every provider, `ConstraintViolationException`, instead of the driver's own (`PostgresException`,
`SqliteException`). It covers every write: the generated and row-form insert, update and delete, `InsertManyAsync`,
upserts, link writes, orphan deletes, `GraphSave.SaveAsync` and every statement inside a `UnitOfWork`.

```csharp
try
{
    await UserOrm.InsertAsync(db, new User { Id = Guid.NewGuid(), Email = "a@example.org" });
}
catch (ConstraintViolationException e) when (e.Kind == ConstraintViolationKind.Unique)
{
    // e.ConstraintName, e.Table and e.Column are filled in when the provider's driver reports them (null otherwise);
    // e.InnerException is the driver's exception, untouched.
}
```

- `Kind` is `Unique` (a unique index or constraint, a primary key), `ForeignKey` (a missing parent on a write, or a
  delete or update of a parent that a row still references), `Check` or `NotNull`. A parent delete or update blocked by
  an `ON DELETE`/`ON UPDATE RESTRICT` key ([`ReferentialAction.Restrict`](relations.md)) is `ForeignKey` on PostgreSQL
  only: SQLite reports it with a code a trigger `RAISE` shares, so there it stays the driver's `SqliteException`
  ([provider limits](providers.md#constraint-violations)). Portable code that must handle a `Restrict` block catches both
  shapes.
- `ConstraintName`, `Table` and `Column` are the names the driver reports and are `null` where it does not; they are
  never read out of the message text. [Provider limits](providers.md#constraint-violations) says what each provider
  reports.
- The exception derives from `DbException` and forwards `SqlState`, so code that catches `DbException` keeps working.
  Its `Message` names the kind and the identifiers and no row value; the driver's message, which can quote values
  (`Key (email)=(a@example.org) already exists`), stays in `InnerException`.
- Any other failure of a statement, such as a missing table, a deadlock, a conflict clause the database refuses
  (a PostgreSQL exclusion constraint) or a SQLite trigger or data type refusal, is the driver's exception, unchanged.
- A `GraphSave.SaveAsync` failure keeps its `GraphSaveException` (its `Outcome` says whether anything was committed);
  the `ConstraintViolationException` is its `InnerException`, where the driver's exception used to be.
- Reads, DDL, migrations and maintenance are not classified. A constraint that the database checks only at `COMMIT`
  (a deferred one, which the library never creates) surfaces from the commit as the driver's exception.
- A statement is read by the provider of the context that compiled it, and by no other: a provider that does not
  implement `ISqlProvider.ClassifyConstraintViolation` classifies nothing, so its drivers' exceptions stay as they are,
  whatever other contexts or providers the process holds. A provider that wraps another has to pass the call on
  ([provider limits](providers.md#constraint-violations)).

The [demo](../demo/README.md) shows the four kinds in chapter 17i.

## JSON columns as typed properties

A property of a record, a class, a struct, a list, a dictionary, an enum or a `JsonLiteValue`, each also nullable, is stored as a
JSON column when it is marked `[JsonColumn]`. The column is the provider's JSON type, `jsonb` on PostgreSQL and JSON text
on SQLite, exactly as for a `Jsonb` property; only the C# side is typed. The codec is built in: the generated code calls
`Neemle.JsonLite.JsonCodec`, and [Neemle.JsonLite](https://github.com/neemle/json.lite), which the `Neemle.OrmLite`
package depends on, generates the reader and writer of each `[JsonColumn]` type at build time. There is nothing to
bind, configure or register, and no reflection.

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

- The row mapper reads the column with `JsonCodec.Read<T>(text)`; the generated insert and update write
  `JsonCodec.Write<T>(value)` as a JSON document. A null value of a nullable property is SQL `NULL`, never the JSON
  `null`. Document keys follow JsonLite's naming, camelCase by default; JsonLite's build properties (naming policy,
  enum style, the name and ignore attributes) apply to `[JsonColumn]` types.
- A typed value given to `Row<T>.With` (for `InsertManyAsync` and `UpsertAsync`) or to `Query().Set` and
  `SetCoalesce` is written through the same codec. A `Jsonb` is written as it is; a value of any other type throws
  `ArgumentException` naming the property type.
- The database sees a JSON document, as it does for a `Jsonb` property, so everything that works on a JSON column
  works here: `SetJsonMerge` and the other JSON assignments, the row history (writing the same document again records
  no change, as for a `Jsonb`), and the query helpers `Db.JsonKeyEquals`, `Db.JsonHasKey`, `Db.JsonArrayContainsString`
  and `Db.JsonArrayContainsAny`, which take a `[JsonColumn]` property as their first argument and refuse a column that
  is not JSON with `NotSupportedException`.
- JsonLite writes the shapes in its [supported shapes](https://github.com/neemle/json.lite/blob/main/docs/supported-shapes.md)
  and nothing else. A `[JsonColumn]` type outside them (a tuple, `object`, an interface or abstract type, a
  multi-dimensional array, a set such as `HashSet<T>`, a `byte[]`, a dictionary with a non-string key, a framework type
  not on that list) is a build error, `JSONLITE001` naming the type (a framework type is reported without a source
  location); the library adds no fallback and no reflection. Stored text the type cannot read raises JsonLite's
  `JsonException` from the read, not wrapped. A type whose codec was never generated (JsonLite's generator is not
  loaded because something in the project removed `Neemle.JsonLite`'s analyzer from the compiler's analyzers; the build
  warns with [`ORMLITE062`](generator-diagnostics.md#build-configuration)) is an `InvalidOperationException`
  ("No json.lite codec is registered for T") at the first use; a `[JsonColumn]` type declared in another assembly has to
  be reachable by JsonLite's generator in the assembly of the entity.
- JsonLite's planner has limits: 64 types deep, 256 parts per closed type, 8,192 closed types per plan and 2,000,000
  parts of fuel. Reaching one is reported as `JSONLITE001`, and a plan that fails this way generates no codec for any
  root. Since Neemle.JsonLite 0.1.1 a document can also differ from 0.1.0 for two shapes: an ignore attribute on an
  override is now honoured, and a base property hidden by a more derived accessible member is left out.
- A null value of a `[JsonColumn]` property that is not declared nullable is bound as SQL `NULL`, like any null; the
  library adds no check of its own, so the provider's `NOT NULL` refuses it and names the table and the column.
- A `[JsonColumn]` holds a JSON document, not a single value. A record, a class, a struct, a list, a dictionary, an enum
  and a `JsonLiteValue` are accepted (each also nullable); a property of a number, `bool`, `char`, `string`, date, time or
  `Guid` type (nullable or not) is [`ORMLITE056`](generator-diagnostics.md#entity-mapping) at build time, nullable or
  not. Use a plain column for such a value, or wrap it in a record.
- `Jsonb` properties are unchanged.
- A variant of a [single-table family](#single-table-inheritance) may have `[JsonColumn]` members of its own. They work
  as on any entity: the variant's repository and the root's (which writes them off the variant instance) go through the
  same codec, and a sibling variant's row leaves the column NULL.
- A property cannot be both `[Embedded]` and `[JsonColumn]` (`ORMLITE050`).
- The hidden JSON column of an entity's [custom fields](#custom-fields) is the `CustomFields` property, which takes no `[JsonColumn]`.

The [demo](../demo/README.md#typed-json-columns) uses it as it is: its project sets no JSON build property.

## Custom fields

An entity takes fields the application defines (a tenant's extra columns, a form's answers) with one property of the type
`CustomFields`. The ORM stores them in one hidden JSON object column, `jsonb` on PostgreSQL and JSON text guarded by
`CHECK (json_valid(...))` on SQLite, and exposes them as named, typed values: you handle no JSON text, no `Jsonb` and no
codec. It is the implicit `[JsonColumn]`: the same JSON column and the same [Neemle.JsonLite](https://github.com/neemle/json.lite)
dependency, written by the library instead of declared by you.

```csharp
[Table("customers")]
public sealed class Customer
{
    [Key] public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public CustomFields Fields { get; set; } = new();
}

var customer = new Customer { Id = Guid.NewGuid(), Name = "Acme" };
customer.Fields.Set("Tier", "gold").Set("seats", 25).Set("renews", new DateOnly(2027, 1, 31));
await CustomerOrm.InsertAsync(db, customer);

var read = (await CustomerOrm.GetAsync(db, customer.Id))!;
var seats = read.Fields.Get<int>("seats");                    // 25
if (read.Fields.TryGet<string>("Tier", out var tier)) { }      // "gold"
```

- **The column.** `Fields` maps to one column named by the usual convention (`fields`) or `[Column]`. It is `NOT NULL` with the
  empty object `'{}'` as its default, so an entity that sets no field stores `{}` and reads an empty bag. The baseline
  migration creates it with the table. To add it to a table that already holds rows, use the existing typed
  `AddJsonbColumn(table, name, nullable: false)` in a migration of your own (see
  [Add custom fields to an existing table](migrations.md#add-custom-fields-to-an-existing-table)); the old rows read an empty bag.
  The development schema diff treats the column as it treats every JSON column: it reports it and never applies it.
- **Members.** `Get<T>(name)`, `TryGet<T>(name, out value)`, `Set<T>(name, value)` (returns the bag, so calls chain),
  `Remove(name)`, `Contains(name)`, `Names` and `Count`. `Names` lists the fields in the order the stored object keeps them
  (shorter names first, then by ordinal), whatever order they were set in.
- **Names.** A field name matches `[A-Za-z_][A-Za-z0-9_]{0,62}`: ASCII letters, digits and underscores, not starting with a
  digit, at most 63 characters, case-sensitive (`Colour` and `colour` are two fields). Any other name is an
  `ArgumentException` naming that rule, at every member that takes a name and before any statement runs. A name is only a JSON
  key, never an SQL identifier, so no identifier rule applies to it.
- **Value types.** `string`, `bool`, `int`, `long`, `decimal`, `double`, `Guid`, `DateOnly`, `DateTimeOffset`,
  `IReadOnlyList<string>` and `JsonLiteValue`. Nothing else is supported: not a nullable value type (`int?`), not a `List<string>`
  or an array (type it `Set<IReadOnlyList<string>>(name, list)`), not `object`. Another type is a `CustomFieldException` at run
  time, and where the type is known at the call it is the build error [`ORMLITE059`](generator-diagnostics.md#entity-mapping).
  A `decimal` keeps its scale (`1.50` stays `1.50`), a `DateTimeOffset` keeps its offset, a `DateOnly` and a `Guid` keep their
  value, a list keeps its order, and a `double` is stored by value (the canonical form of the database may print it again).
  Getting a number as another numeric type works where the value fits (`12` reads as `int`, `long`, `decimal` and `double`).
  `NaN` and an infinity are refused by `Set` with an `ArgumentException`; so are a list with a null in it and text that holds a
  lone surrogate.
- **Null and absent.** `Set<string>(name, null)` (a null string or list, or `JsonLiteValue.Null`) removes the field, as `Remove(name)`
  does; a bare `Set(name, null)` does not compile, because `null` gives the compiler no type for `T`. A JSON `null`
  stored by another tool reads as absent. An absent field and a removed one read alike: `Contains` is false, `TryGet` is false
  and `Get` throws.
- **A read that does not fit.** `Get<T>` of a field that is absent, of another JSON kind, or that does not fit `T` (for example
  `3000000000` as `int`) throws one exception, `CustomFieldException`, whose message and properties `Field`, `Expected` (the type
  asked for) and `Stored` (`absent`, `null`, `string`, `number`, `bool`, `array` or `object`) name the field, the type and what is
  stored. `TryGet<T>` returns false in those cases. A stored column that is no JSON object is the same exception on the read of
  the entity.
- **Writing the whole entity.** Insert, update, upsert, `InsertMany` and a graph save write the whole bag and replace the stored
  object, so a field another writer changed since you read the entity is overwritten (last writer wins; an entity with a
  `[Version]` keeps its existing check). To change one field without that, use
  [`SetCustomField` and `RemoveCustomField`](queries.md#change-one-custom-field-in-one-statement). A null bag is written as `{}`.
  Keys another tool stored under a name outside the grammar are kept and written back, listed in `Names` and `Count`, and cannot
  be named; a stored JSON `null` is dropped the first time the entity is written.
- **Where it may be declared.** On a `[Table]` entity or a `[SingleTable]` root, declared or inherited, once. A second one is
  `ORMLITE057`. A view, a `[CalculatedLower]` or `[NotAColumn]` property, `[JsonColumn]` or `[Embedded]` on it, a nullable
  `CustomFields?`, the key (a `[Key]`, an external mapping's `Key = true` or a property named `Id`), a static property, and a
  property that is not public with a getter and a setter are `ORMLITE058`. A variant of a
  single-table family may not declare one (`ORMLITE055`: declare it on the root, where every variant reads and writes it), and a
  `CustomFields` property inside an embedded class is no scalar leaf (`ORMLITE050`). A provider whose manifest says
  `JsonDocument=None` is refused by `ORMLITE015` and, at run time, by `CapabilityNotSupportedException`.
- **History and Native AOT.** The row history of a `[SoftDelete]` table treats the column like any JSON column: writing the same
  bag again, in any key order, records no change, and one changed field is one recorded change. The bag, the
  `SetCustomField` calls and the generated mapping use no reflection and no dynamic code, so they run in a Native AOT
  binary.
- **Querying them.** `Db.CustomField<T>`, `Db.CustomFieldHas` and `Db.CustomFieldContains` filter and order a query by a
  custom field, the same on both providers, with no JSON text in the application: see
  [Filter and order on a custom field](queries.md#filter-and-order-on-a-custom-field).
- **Out of scope.** Indexing by a custom field is a separate feature. The application keeps the
  definitions of its fields (names, types, required, allowed values); the ORM only stores and reads them.

## Column and entity rules

- A column is a public instance property with an accessible getter and an accessible setter or init accessor.
  The generator supports `required` and init-only properties.
- A private setter or unusable key produces [`ORMLITE023`](generator-diagnostics.md#entity-mapping).
  Indexers are excluded. A type the generator cannot construct produces `ORMLITE024`. The generated `new T()` calls the
  parameterless constructor, otherwise the only constructor callable without arguments; two or more of those with no
  parameterless one (optional-parameter and `params` ones alike) are refused rather than ranked.
- Navigation keys must map to compatible columns. Only one managed entity may map a given table.
- Set [`OrmLiteProviders`](build-properties.md#provider-capability-checks) to validate declarations and calls
  against the providers you target.

For a complete example of navigation properties and foreign keys, see [Relations](relations.md).

For more models, see the [demo entities](../demo/Tracker/) and [generator diagnostics](generator-diagnostics.md).
