# Migrations

[Documentation](README.md)

## Write and apply a migration

The generator writes a baseline migration for your entities and one for their indexes; your own changes are classes
marked `[Migration]` that write only typed operations, so the same migration runs on either provider:

```csharp
using Neemle.OrmLite;

[Migration("0100_welcome_note", Reversibility.Reversible)]
public sealed class WelcomeNote : Migration
{
    private static readonly Guid Id = new("31e91bb8-5c08-45c4-8f80-59f8359429d0");

    public override void Up(MigrationBuilder b) =>
        b.InsertData("notes", ["id", "title", "stars"], [Id, "welcome", 0]);
    public override void Down(MigrationBuilder b) => b.DeleteData("notes", "id", Id);
}
```

## Seed data and value limits

A row can also be given as an object, `b.InsertData(NoteOrm.Descriptor, NoteOrm.Values, new Note { ... })`; the object has the shape of the entity today, so
such a migration must come after the ones that add its columns.

`InsertData` and `DeleteData` write their values as quoted, invariant literals (a Guid, a date or time and an enum name
become single-quoted text, and a number keeps its invariant spelling whatever the thread culture is); an empty
`InsertData`, a `null` in `DeleteData`, a non-finite number, a value of a type with no literal form, and a string or
character that holds a NUL character or a lone surrogate is refused when the migration is built. On PostgreSQL a string
that holds a backslash is written as an escape string (`E'a\\b'`), so its meaning does not depend on
`standard_conforming_strings`; on SQLite a backslash is an ordinary character and nothing changes.

On SQLite a decimal value in `InsertData`, `DeleteData` or a view definition is written as quoted text (`'1.10'`), so
it keeps its scale and every digit the way a bound parameter does; on PostgreSQL it stays a bare numeric literal.

A null array given to `InsertData` or `DeleteData` is an `ArgumentNullException`, and negative zero is written as `0`.
Two limits of the targets are accepted, not worked around: SQLite stores an integer in 64 bits, so a `ulong` above
`long.MaxValue` is read back as a REAL (store it as text or a decimal); PostgreSQL keeps a moment to the microsecond,
so ticks beyond the sixth fractional digit are rounded when the row is stored.

## Apply pending migrations

`db.MigrateAsync()` applies every version not yet recorded in `schema_migrations`, in ordinal order, one
transaction each, for every assembly of the process that holds `[Table]` or `[Migration]` classes and references the
package: the build registers each assembly's generated contributions at start-up, with no reflection, so nothing is
named in code. `db.MigrateAsync(contributions)` applies an explicit list instead (a test, or an assembly the process has
not loaded yet), and `MigrationRunner.RunAsync(dataSource, provider, contributions)` is what both call;
`RevertAsync` runs a migration's declared or derived `Down` and refuses a migration declared `Irreversible`. A
migration whose operations are all reversible gets its
`Down` derived. Raw statement text exists only as the provider-scoped `MigrationBuilder.Raw(providerId, text)`
escape hatch.
Because the baseline is one recorded version, a table for an entity added after the first run is not created by
re-running. Write a `[Migration]` with `CreateTable` for it, or review the supported schema-diff fixture workflow below.

`MigrationRunner.RunAsync` refuses a list that carries one version twice, applied or not, by name, before it touches
the database and before any provider refusal. On PostgreSQL it takes the advisory lock before it creates the history
table, so replicas migrating an empty database together queue on the lock, and it renders and validates every pending
migration before the first one begins, so a render or capability refusal in a later migration leaves the earlier ones
unapplied, as on SQLite; a SQL error raised while a migration runs still leaves the earlier ones committed.

## Limit how long a migration waits or runs

A migration can say how long its unit may wait for a lock and how long any one statement may run, with two typed
calls on the builder it already receives. Nothing here takes SQL text:

```csharp
[Migration("0200_add_index", Reversibility.Reversible)]
public sealed class AddNotesIndex : Migration
{
    public override void Up(MigrationBuilder b) =>
        b.LockTimeout(TimeSpan.FromSeconds(5))
         .StatementTimeout(TimeSpan.FromMinutes(2))
         .CreateIndex("ix_notes_stars", "notes", "stars");
}
```

Both are optional and apply to that migration's unit only: the next migration, and everything else that uses the
database, runs as it did. A migration that declares neither runs exactly as before. A second call replaces the first.
A zero, a negative value or one above 2147483647 milliseconds is refused by name (`ArgumentOutOfRangeException` naming
`LockTimeout` or `StatementTimeout` and the value, and the migration when the options come with a contribution) while
the migration is read, before any unit of the run executes. An explicit `MigrationContribution.Of(version, reversibility, plan, options, down)` takes a `MigrationOptions`
instead of the builder calls (the four-parameter `Of` is unchanged); `MigrationBuilder.Options` shows what a builder declared.

A lock wait or a statement longer than its limit fails the unit with the engine's own error, the unit's transaction
rolls back, and `schema_migrations` has no row for that version; migrations applied before it stay applied. Reverting
is a unit as well: a `Down` you write declares its own limits on its builder, and a derived `Down` takes the limits of
the `Up` it undoes.

How each provider applies them ([capability](providers.md#capability-matrix) `MigrationTimeouts`):

| | PostgreSQL (Native) | SQLite (Emulated) |
| --- | --- | --- |
| `LockTimeout` | `lock_timeout` set for the unit's transaction only (`set_config(..., true)`), in milliseconds; gone at commit or rollback | bounds the wait for the single-writer gate and the driver's wait for the write lock at the start of the unit and at commit (the connection's `Default Timeout`, whole seconds rounded up); put back when the unit ends |
| `StatementTimeout` | `statement_timeout` for the unit's transaction only, in milliseconds, and the command timeout of the unit's commands | the command timeout of the unit's commands (whole seconds rounded up): it bounds a statement's wait for a busy database, and does **not** interrupt a statement that is running |

The statement timeout reaches every command of the unit: the runner's own (the history check, each statement, the
history row), the two commands that install the settings on PostgreSQL, and, on SQLite, the commands its planner runs
(catalog reads for a table rebuild, `PRAGMA foreign_key_check`, and the `foreign_keys` pragmas that surround the unit).
The `BEGIN` and `COMMIT` of a SQLite unit wait as long as the lock timeout, whatever statement timeout the unit also
declares: the statement timeout never governs them (so a lock timeout of 5 seconds with a statement timeout of 2 minutes
waits 5 seconds for the write lock, and 2 minutes for a statement), and a shorter statement timeout does not cut the wait
for the lock short. A unit that declares a statement timeout and no lock timeout leaves them at the connection's ordinary
wait (its `Default Timeout`), as a migration that declares nothing has it.

The driver's command timeout is whole seconds on both, so a sub-second value rounds up for it; PostgreSQL's own
settings keep the milliseconds.

On PostgreSQL the driver's own command timeout (Npgsql's `Command Timeout`, 30 seconds unless the connection string says
otherwise) still bounds every command of a unit that declares no `StatementTimeout`, so a `LockTimeout` longer than it is
cut short by the driver, with a driver timeout instead of `lock_not_available`. To wait longer for a lock, declare a
`StatementTimeout` at least as long as the wait you want (it is the unit's command timeout) or raise `Command Timeout`.

A run reads a migration's `Up` once, for its operations and its options together, and a revert reads it once, through the
derived `Down`; a contribution whose `Nodes` a consumer replaces (`contribution with { Nodes = ... }`) runs those operations and
asks nothing of its unit, as it did before options existed; an `Up` that depends on anything but its builder can disagree with itself between runs, never within one. The limits cover the migration's unit, not the history-table bootstrap or the run-wide advisory
lock, and a provider that states `MigrationTimeouts` as `None` refuses a migration that declares them, by
name, before the unit runs. The [demo](../demo/README.md) shows a unit that waits too long for a lock and is rolled back.

## Foreign keys: fresh baseline and existing databases

For a fresh generated baseline, opt in with `[ForeignKey(name, onDelete)]` or
`[LinkForeignKey(end, name, onDelete)]` on a supported relation. The baseline creates inline named constraints
and orders parents before children. See the [relation shapes, actions and examples](relations.md#opt-in-for-a-fresh-baseline).
Models with no opt-in declarations keep their existing loader behavior and baseline sequence, DDL and version.

The generated `0000_baseline_<token>` is one recorded migration. Adding or changing a foreign-key attribute
after it has run does **not** add, replace or remove constraints in that database. The attribute does not create
a foreign-key reconciliation migration, change the baseline identity or repair existing rows. Do not delete or
rewrite migration history to force a baseline replay.

For an existing database, write a new, explicitly versioned migration using `AddForeignKey` (and an appropriate
`Down`, where reversible). The [relations tutorial](relations.md#keep-the-explicit-migration-route) shows this
manual route. Check existing rows against the target key and resolve orphan rows before applying the constraint;
`SetNull` also requires a nullable local column. Review the generated operations and your recovery plan before
applying an upgrade. SQLite may need a [table rebuild](#provider-behavior-during-schema-changes).

Choose one owner for each constraint: an inline fresh-baseline declaration or a manual migration that adds it.
A manual migration that adds a constraint already created by the baseline would try to create it twice. Keep
in mind that upgrade migrations also run on fresh databases. For a model shared by fresh and deployed databases,
retaining the manual route avoids introducing a second owner for the same constraint.

Foreign-key delete actions concern physical deletes, not soft-delete updates or implicit graph saves. On SQLite,
also check [effective connection enforcement](relations.md#check-sqlite-enforcement); explicit
`Foreign Keys=False` leaves constraints unenforced even when they appear in the catalog.

The executable [upgrade-boundary case](../examples/foreign-keys/UpgradeCases.cs) stores an orphan under an
already-recorded baseline, then confirms that later FK metadata leaves its catalog, data and history unchanged.
The [fresh/repeated migration cases](../examples/foreign-keys/README.md#fresh-baseline-and-existing-databases)
show the separate fresh-schema path and unchanged history/constraint counts on repetition.
[ConfigurationCases.cs](../examples/foreign-keys/ConfigurationCases.cs) explicitly opens SQLite with
`Foreign Keys=False`, observes `PRAGMA=0` and demonstrates an **unenforced** orphan write; this is a
SQLite-specific connection option, not PostgreSQL behavior.

## One-to-one integrity in fresh and existing databases

An explicit one-to-one owner declares OneToOne, ForeignKey with a required physical delete action, and
OneToOneUnique; the other endpoint declares InverseOneToOne. See the
[actual typed pair](relations.md#6-declare-and-load-one-to-one-relations) and
[public demo declarations](../examples/one-to-one/README.md#declare-one-owner-and-inverse).

For a fresh supported schema, the baseline creates the exact FK plus a plain unfiltered unique index over only
the owning FK column. The unique index follows the baseline tables/inline FKs and precedes seed/manual contributions.
It is baseline-owned, excluded from ordinary IndexSetHash and index reconciliation; discovering it does not create
an upgrade or acquire an existing index. Multiple optional NULL FKs remain valid and unrelated. The
[catalog](../examples/one-to-one/CatalogCases.cs) and [integrity](../examples/one-to-one/IntegrityCases.cs) cases
check the physical constraints and actual database behavior.

Adding this metadata after a baseline has been recorded does not retrofit either constraint, repair duplicates
or orphans, rebuild tables, replace indexes or rewrite migration history. The
[upgrade case](../examples/one-to-one/UpgradeCases.cs) retains its old duplicate orphan rows, unchanged history
and reconciliation hash. Existing databases need a reviewed explicit migration installing both the FK and exact
unique index, preceded by orphan/duplicate validation and an appropriate recovery plan. Keep one owner for each
constraint and account for manual migrations also running on fresh databases.

Physical delete actions remain separate from soft-delete visibility and ORM saves; ownership does not infer
Cascade. Confirm effective SQLite enforcement as well as catalog shape. Follow the demo's
[case overview](../examples/one-to-one/README.md#existing-databases-and-unsupported-shapes),
[package/JIT instructions](../examples/one-to-one/README.md#prepare-and-run) and
[NativeAOT instructions](../examples/one-to-one/README.md#nativeaot) on disposable databases.

## Review schema differences in an isolated fixture

Schema diff supports complete-known missing simple managed tables and new nullable nonkey columns without defaults.
Unknown metadata or unsupported/destructive differences block executable artifact emission; other changes still need
explicit manual migrations.

A table with a `[DatabaseGenerated]` key is created with the same identity the baseline builds: PostgreSQL
`GENERATED BY DEFAULT AS IDENTITY` and SQLite `INTEGER PRIMARY KEY AUTOINCREMENT`. Re-diffing such a table, whether
the baseline or schema diff built it, is `NoOp`. Schema diff refuses to create two kinds of identity table, reporting
them as `unsupported-create-effects` (`ManualRequired`), so the baseline or a manual migration has to create them:

- an `int` identity table on SQLite, whose int-range `CHECK` schema diff does not create;
- a PostgreSQL table whose identity sequence name (`<namespace>.<table>_<column>_seq`) is not a plain lowercase
  identifier of at most 63 bytes;
- a PostgreSQL identity table whose sequence name is also the name of another table in the target, or of another
  identity's sequence, and a table whose name is the sequence name of an identity in the target.

Adding a column to an existing identity table is also `ManualRequired` in two cases: on PostgreSQL, where the identity
sequence is a dependency outside the table, and for an `int` identity on SQLite, whose int-range `CHECK` is a constraint
of the table. On SQLite an `int` and a `long` identity are both stored as an `AUTOINCREMENT` integer, so schema diff
compares the key column's constraint instead: an `int` identity must carry exactly the int-range `CHECK` the baseline
builds, and a `long` identity none. Anything else on the key column (no `CHECK`, or another one such as
`CHECK (id >= 0)`) is reported as `identity-range` (`ManualRequired`). On PostgreSQL schema diff reads the identity's
generation mode and the options of its sequence (never its current value): the baseline builds
`GENERATED BY DEFAULT AS IDENTITY` with a sequence of the key's type, `START 1`, `INCREMENT 1`, `MINVALUE 1`, the type's
largest value as `MAXVALUE`, `CACHE 1` and `NO CYCLE`. Any other policy (for example `GENERATED ALWAYS`, or a sequence
altered to `MAXVALUE 2 CYCLE`) is reported as `identity-policy` (`ManualRequired`).

When a SQLite migration rebuilds an `AUTOINCREMENT` table (for example to add a column with an expression default),
the rebuilt table keeps the table's high-water mark in `sqlite_sequence`, so a key whose row was deleted before the
rebuild is never handed out again.

The runnable demo uses the same cases and assertions on PostgreSQL and SQLite, in JIT and NativeAOT:

- [Compare and review](../tests/SchemaDiffAot/README.md#compare-and-review): public observation, comparison and emission
  identify the supported changes without changing the original row or migration history.
- [Apply and repeat](../tests/SchemaDiffAot/README.md#apply-and-repeat): explicitly apply the reviewed artifact to an
  owned isolated fixture, re-diff to `NoOp`, then repeat without a new migration unit or history entry.
- [Down and up](../tests/SchemaDiffAot/README.md#down-and-up): exercise the inverse and reapply while retaining original
  data. **Down loses values written to the new field and table after Up**; back up and restore them if they must survive.

SQLite's ordinary `TEXT PRIMARY KEY` and inline `INTEGER PRIMARY KEY DESC` declarations can physically allow NULL.
`ObserveAsync` retains that nullability, so a required nonnullable target reports `NullabilityChange`/`ManualRequired`
instead of `NoOp`; see the [seven SQLite key-nullability cases](../tests/SchemaDiffAot/README.md#sqlite-primary-key-nullability).
Explicit NOT NULL keys and proven INTEGER rowid aliases keep their supported nonnullable behavior.

Follow the demo's [Docker JIT and NativeAOT run instructions](../tests/SchemaDiffAot/README.md#run), using a fresh owned
SQLite file or disposable PostgreSQL 19 fixture for each invocation. The PostgreSQL demo creates its own named database;
remove the owned fixture after verification. Comparing, generating or exercising a fixture grants no production
execution authority; deployed destructive changes require their own explicit authorization and recovery plan.

## Materialized views (PostgreSQL)

Declare the view entity with `[View("name", Materialized = true)]`; nothing else changes. The definition is built as
for any view (`b.From<T>().Where(...).AsView<TView>(...)`), and `CreateView`/`CreateViews` then emit
`CREATE MATERIALIZED VIEW name AS ...` (the rows are computed when it is created). `DropViews` and the derived Down emit
`DROP MATERIALIZED VIEW`. Reads use the generated `TViewOrm.Query(db)` and `Map`, like any view, and return the stored
rows: they do not change when the base tables change. `await db.RefreshMaterializedViewAsync<TView>(ct)` runs
`REFRESH MATERIALIZED VIEW name`; an error from the server (for example the view does not exist) propagates as is.

SQLite has no materialized views (capability `MaterializedView=None`): a migration that creates or drops one and a
refresh are refused with `CapabilityNotSupportedException`: the refresh and `MigrationRunner.ApplyAsync` before any
I/O, a versioned `MigrateAsync` run before a migration statement, after it has created its `schema_migrations` history
table. A refresh on a `ForReads()` context is refused too. PostgreSQL has no
`CREATE OR REPLACE MATERIALIZED VIEW`; `ReplaceView` of a materialized view reaches the server, which refuses it, so
drop and create it instead. The runnable case is the demo's
[`materialized-views` case](../demo/README.md#materialized-views).

## Development schema sync

**Development only.** `DevelopmentSchemaSync` is a thin command over the schema diff above for a database you can throw
away. `PreviewAsync(db, model)` observes the model's managed tables in the provider's default namespace (`public` on
PostgreSQL, `main` on SQLite) and returns the `SchemaDiffReport`; it writes nothing. `ApplyAsync(db, model)` applies
the report only when every change is a missing table or a missing nullable column; any other difference (a dropped or
renamed column, a type, nullability, default or key change, unknown metadata) throws `DevelopmentSchemaSyncException`
that lists every change, and nothing is applied, not even the safe part. What a completed apply records in
`schema_migrations` depends on the database: when the model's baseline (`0000_baseline_<token>`) is not in the history
yet, none of the model's tables exists, and apply runs the model's own generated migrations, which create those tables
and record the baseline (and the model's generated index and reconciliation versions); when the baseline is there, apply
adds the missing tables and nullable columns and records one `9800_development_sync_NNNNNN` version. Either way the
existing rows are kept, and running it again returns `NoOp` and writes nothing. `ApplyAsync` on a `ForReads()` context is
refused before any I/O (`PreviewAsync` stays allowed there). Foreign keys, unique constraints and other CHECK constraints are
not compared with the database (the key, NOT NULL and the identity CHECK are), so a declared foreign key is never created on
an existing table. A model that adds a new column to a table that declares a foreign key is `ManualRequired` (apply throws),
because the column may carry the key; a model that adds a new table that declares a foreign key is `ManualRequired` as well
(it already was). A model whose tables already match is `NoOp` whether or not the database holds the key, and a key declared
or removed on a column that already exists is not seen. A one-to-one column added to an existing table is applied as a plain
nullable column, without its foreign key and its unique index (a known limitation, ORML-357, deferred), so a development
database must add them by a reviewed migration. A type, nullability or default difference on an existing column is `ManualRequired` and
the diff never emits `AlterColumn`: write it as a reviewed migration with [`MigrationBuilder.AlterColumn`](#change-a-column). A deployed
database changes through reviewed migrations, never through this command. The
runnable case is the demo's [`schema-sync preview|apply` case](../demo/README.md#development-schema-sync).

## Migration operations and rollback

A migration body is written with the typed
`MigrationBuilder` (`CreateTable`, `AddColumn`, `CreateIndex`, `InsertData`, `DeleteData` and the rest); each
operation is recorded as a node, classified as reversible, lossy or unknown, and rendered by the provider. A
migration whose operations are all reversible gets its `Down` derived from `Up` by `Migration.Down`. `MigrationBuilder.Raw(providerId, text)`
is the one escape hatch for a statement the builder has no method for: it names the provider the text is written
for, it is refused on any other provider, and it has no derived inverse (a migration that holds it writes its own
`Down` or is declared `Irreversible`). You own that statement's dialect and safety. A column type or default is written
with `ColumnType` and `Defaults`, never as text, and none of the builders' convenience methods takes statement text
other than `Raw`. The node-level door is `Add(Node)`: it accepts a `RawSql` node, and a `RawSql` with no provider is
text that no provider owns, so write one only on purpose.

### Partial indexes

`CreateIndex` and `CreateUniqueIndex` take the key as an array, `string[]` columns or `IndexTerm[]` terms, followed by
one or more `IndexCondition` values. Only the rows that match every condition are indexed; the conditions are
AND-combined and written as the index's `WHERE` on both providers:

```csharp
b.CreateUniqueIndex("uq_members_email_live", "members", ["email"], IndexCondition.Null("deleted_at"))
 .CreateIndex(
     "ix_members_open", "members", [IndexTerm.LowerOf("name"), IndexTerm.Desc("rank")],
     IndexCondition.Of("status", IndexFilterOp.Equal, "open"),
     IndexCondition.Of("rank", IndexFilterOp.GreaterOrEqual, 10L));
```

A condition is a column, an `IndexFilterOp` (`IsNull`, `NotNull`, `Equal`, `NotEqual`, `Less`, `LessOrEqual`, `Greater`,
`GreaterOrEqual`) and, for a comparison, a text, number or flag value. The value is rendered as a typed literal (a quote
inside text is escaped), never as statement text, and a value of any other kind is refused where the migration is
written. A unique partial index refuses a second row that repeats a key inside the filter and accepts a repeat on a row
outside it. A filter is refused by name (`ArgumentException`, parameter `filter`) before any statement of the migration
runs when it is empty (call the overload without a filter for a full index), when a condition has no column (a null or
empty one, or `default(IndexCondition)`), when a condition's `IndexFilterOp` is not one of the eight, or when a text value
holds a NUL character or half of a surrogate pair (neither is valid in a SQL text literal); the message names
the index and the position of the condition. The existing overloads, with no filter, are unchanged, and a call that both
they and the filtered overloads can bind (two untyped nulls after the table name) keeps binding to them: the filtered
overloads carry `[OverloadResolutionPriority(-1)]`, which the compiler honours from C# 13 (C# 14 is the default for
net10.0). A project that pins `LangVersion` to 12 or lower and writes such a call gets the ambiguity error CS0121; cast
the first null to `string` (`(string)null`), which keeps the call on the overload without a filter. A cast to `string[]`
does not: that call binds the filtered overload and throws `ArgumentNullException`.

The derived inverse of a partial `CreateIndex` is `DropIndex` of the same name, so a migration made of reversible
operations keeps its derived `Down`. A provider whose `PartialIndex` capability is `None` refuses the operation by name
(`CapabilityNotSupportedException`) before any statement of the migration runs, and the build refuses the call
(`ORMLITE016`) when `OrmLiteProviders` names such a provider; the overloads without a filter need no capability.
PostgreSQL and SQLite both hold it `Native`. A typed column predicate for migration operations is planned; these overloads will accept it in addition to
`IndexCondition`. Until then a filter is limited to the eight comparisons above, each on one column.

### Change a column

`MigrationBuilder.AlterColumn(table, column, change)` changes the type, the default and the nullability of one existing
column in one operation. The `change` callback states what to change; each of the three facets can be stated once:

```csharp
b.AlterColumn("orders", "qty", c => c
    .ChangeType(ColumnType.Int32, ColumnType.Int64)   // the type the column has now, and the type it gets
    .SetDefault(0)                                    // a typed value, or Defaults.Now / Defaults.EmptyDocument / Defaults.Text(...)
    .SetNotNull());                                   // or DropNotNull(); DropDefault() removes the default
b.AlterColumn("orders", "total", c => c.ChangeType(
    new TypeRef(ColumnType.Decimal, 10, 2), new TypeRef(ColumnType.Decimal, 12, 4)));
```

A call that states nothing (`ArgumentException`, parameter `change`), a facet stated twice (`InvalidOperationException`
naming the facet) and a type change from a type to itself (`ArgumentException`, parameter `to`) are refused at the call.
No member takes statement text: a default is a typed value or a `Defaults` node, and there is no way to write the
conversion.

**Which type changes are accepted.** Only those that both providers perform with their standard cast and that leave the
same stored value behind. Everything else is refused by name when the migration is checked, before any statement of any
migration of the run, on every provider:

| From | To |
| --- | --- |
| `Int32` | `Int64`, `Double`, `Decimal`, `Text` |
| `Int64` | `Decimal`, `Text` |
| `Uuid` | `Text` |
| `Decimal(p, s)` | `Decimal(p', s')` when the new type keeps every fractional digit: `s' >= s` with any `p'`, or an unbounded `Decimal`; an unbounded `Decimal` stays unbounded |

The rest are refused on purpose, each for a reason one of the engines would answer differently: `Int64` to `Int32` (SQLite
keeps no range, so a value that does not fit is never refused there), `Double` or `Decimal` to an integer (PostgreSQL
rounds, SQLite truncates), `Int64` to `Double` (digits above 2^53 are lost silently on both), `Decimal` to `Double` or the
reverse (SQLite stores a decimal as text), a decimal scale reduction (PostgreSQL rounds silently, SQLite's check fails),
`Timestamp` and `Date` into each other (the PostgreSQL session time zone decides, SQLite keeps the time part), and `Bool`,
`Double`, `Timestamp`, `Json` or `Decimal` into `Text` (each provider writes its own text form). A host that needs one of them
adds a new column, copies the data with a conversion it checks itself, and drops the old column, or writes the conversion
for one provider with `Raw`. A decimal wider than 28 digits is refused on SQLite only, as everywhere else.

**PostgreSQL** runs one `ALTER TABLE` statement with a clause per facet, in the order type, default, nullability, and
never a conversion clause: the engine converts the stored values and the existing default itself. A type change between
`integer`, `bigint`, `numeric` and `text` rewrites the table under an `ACCESS EXCLUSIVE` lock, and the engine rebuilds the
indexes of the column; declare `LockTimeout` and `StatementTimeout` on the migration (see
[Limit how long a migration waits or runs](#limit-how-long-a-migration-waits-or-runs)). The engine refuses a type change
of a column that a view, a materialized view or a rule reads: drop the view, change the column, create the view again, in
that order. Setting `NOT NULL` over rows that hold a NULL fails the unit with the engine's error, and the unit is rolled
back.

**SQLite** has no `ALTER COLUMN`, so the operation is planned against the live table as one rebuild: the stored text of
that one column is edited clause by clause (its type, `NOT NULL`, `DEFAULT`, and for a decimal its `COLLATE` and `CHECK`;
every other clause of that column stays as stored), the rows are copied, and the table's other definitions, indexes,
triggers and views are put back exactly as they were written, as for the other rebuilds in
[Provider behavior during schema changes](#provider-behavior-during-schema-changes). A rebuild copies every row. A change
that alters no stored text (`Int32` to `Int64`, `Uuid` to `Text`, a rule or a default already as asked) plans nothing and
copies nothing. The text of the column must be one the library can split: a clause it does not know, or a `DEFAULT` it
cannot delimit, is refused by name with the stored text quoted, never guessed.

**Stored SQL that reads the column (SQLite).** Everything the rebuild puts back is read again by SQLite under the column's
new type, where PostgreSQL refuses a type change under it (a rule `c > 10` would compare text with a number, a partial
unique index `WHERE c > 5` would let a row leave the index and accept a duplicate, a generated column would flip its value).
So when a type change rewrites the stored type (`Int32` to `Text`, `Double` or `Decimal`, a decimal precision or scale; not
`Int32` to `Int64` or `Uuid` to `Text`, which plan nothing and read the same values afterwards), the unit is refused by name
before any change of the unit, when any of these reads the column: a `CHECK` rule of the column itself, of another column or of
the table; a generated column of another column; an index whose `WHERE` predicate or key expression reads it (a plain key on
the column itself is rebuilt with the table and reads nothing); a view or a trigger that names it, or that selects every
column of the table; a foreign key of the column, or of any table, that joins it. A name counts as read when it stands as a
name in the stored text (bare, double-quoted, bracketed, back-quoted, in any case, or qualified), and is not the name of a
function called with parentheses; comments and text literals never count; a column of another table with the same name in a
view or a trigger is refused as well, because the library reads tokens and does not resolve names (it errs towards
refusing). A view or trigger that holds the word `NATURAL` is refused too, because `NATURAL JOIN` reads every column of the
same name without spelling it; that includes a view or trigger over the table that holds a column or alias spelled
`natural`, and a trigger of the table itself that holds the word. What is guaranteed is that every reader named above is
refused and that the scan errs towards refusing; a reader the stored text does not show (a virtual table that reads the
column through its option text) is outside it. Stored SQL the library cannot read is refused the same way. The message names the column and the reader
(the index, the view, the trigger, the generated column) and does not repeat stored text. The way on is the one PostgreSQL
asks for: drop the reader, change the column, create it again. A change that is not a type change keeps everything as stored.
A primary key column and a generated column are refused by name on SQLite (PostgreSQL allows a key's type change; both
refuse `DROP NOT NULL` on a key): that is a known parity gap. Setting `NOT NULL` over NULLs fails in the copy and rolls the
unit back with the table as it was.

**A column change is its own operation.** A hand-built `Script` that holds an `AlterColumn` is refused by name at validation
on every provider (a script is planned member by member from the state before it, so a second change of one column would
undo the first); add each change as an operation of the migration, in the order it should run.

**The stated type is checked.** `ChangeType(from, to)` names the type the column has now, and the unit reads the live
column before its first statement and fails by naming the table, the column, the live type and the stated type when they
differ (also for a column added earlier in the same unit). PostgreSQL compares the catalogue's type; SQLite compares the
declared type and, for a decimal, its precision and scale, so it tells integer, real and text apart and a decimal from the
other text kinds, but cannot tell `Int32` from `Int64` or `Uuid` from `Text`. A change that states no type reads nothing.
A third-party provider that runs the generic statement planner gets the static check only.

**Rollback.** The operation records nothing about the column's earlier default or nullability, so it is classified
`Unknown` and has no derived inverse: a migration that holds it declares its own `Down` (`AlterColumn` again, or `Raw`),
or is `Irreversible`. The build warns (`ORMLITE017`) when a `Reversible` migration holds it without a `Down`. The
development schema sync is unchanged: a type, nullability or default difference stays `ManualRequired` and the diff never
emits `AlterColumn`; write the reviewed migration instead.

## Provider behavior during schema changes

On SQLite the runner has no advisory lock to take: each version runs in one IMMEDIATE transaction behind the
single-writer gate, checks the history again inside it, and is validated before any of its statements runs, so an
operation the provider cannot run (a decimal wider than 28 digits, a session lock) is refused by
name and changes nothing. The operations `ALTER TABLE` cannot express (adding, dropping or converting a foreign key,
a column with an expression default or a primary key) are planned against the live schema as a table rebuild: foreign
key enforcement is switched off outside the transaction, the table is copied into a new one, and its indexes,
triggers and views are put back (views first, then the triggers: one defined on a view, one that names a view and one
on another table that names the rebuilt table are dropped before the views and recreated after them), then
`foreign_key_check` runs before the commit. `ADD COLUMN IF NOT EXISTS`,
`DROP COLUMN IF EXISTS` and the marker comments of the live-only index and soft-delete conversions are likewise
emulated from the catalog, and so is the generated index reconciliation: an index is created where its table and columns
exist, skipped where they do not, and a live-only index whose columns already carry a total unique index is refused by
name. On PostgreSQL an index is looked up through its own table, and an index name that another relation of the same
schema already holds is refused by name, because index names are schema-global there; table, index and column names with
quotes, percent signs, whitespace or dollar tags are quoted and escaped in every generated block, and a table lookup
accepts only an ordinary or partitioned table.
## Revert and audit migrations

`MigrationRunner.RevertAsync` runs a migration's declared or derived `Down` and forgets
its version on either provider; a migration declared `Irreversible` is refused by name before anything runs, and the
generated baseline (it would drop every managed table with its rows) and the generated index reconciliation are
declared `Irreversible`. A declaration that is not a named member of `Reversibility` is refused the same way, and
`MigrationRunner.RunAsync` refuses it, a blank version and a default entry before any statement.
`MigrationOps.Audit(contribution, provider)` compares a hand-built entry's declaration with its operations (a
`Reversible` entry that holds an operation with no inverse and no `Down`, an `Irreversible` entry whose every operation
can be inverted); the runner does not refuse on a finding, so call it from a startup check or a test of your own.

## Recover generated migrations

Recovery plan of the three generated `Irreversible` entries (the migrations are applied by `MigrateAsync`, which a
deployment already authorises; none of them records the state it replaced):

- **Baseline (`0000_...`)** creates the managed tables and join tables with `CREATE TABLE IF NOT EXISTS`, so it
  touches no existing row. Its inverse would drop every managed table with its rows, which is why it is not
  reversible. Recovery: restore the database from a backup; on an empty database running the migration again creates
  the tables.
- **Index reconciliation (`9900_orm_index_reconcile_...`)** repairs index definitions only: it drops an index whose
  definition drifted and creates it again, and touches no table data. Recovery: migrate again (the version changes when
  the set of declared indexes changes) or recreate the index by hand from its declaration.
- **Row history (`9900_orm_history_reconcile_...`)** installs `row_history`, the capture function and its triggers; no
  table data is touched and rows already captured are kept. Recovery: migrate again, or drop the triggers and the
  function and migrate again.

## How reconciliation versions are assigned

The two version names of `9900_` carry a hash of what the assembly declares: the index reconcile the set of declared
indexes (table, index name, uniqueness, live column, columns), the row history the tables it covers and their key,
soft, tenant and unversioned columns, plus the actor setting name when it is not the default `ormlite.actor` (the
capture function names it, so a changed setting installs the function again). The hash is computed by the core from
those declarations alone, so the names are
the same whichever providers the process loads. An earlier build hashed the statements the PostgreSQL provider rendered whenever
that provider was loaded, so a PostgreSQL database created by that build carries the other names;
`MigrateAsync` there finds both versions unrecorded, runs them once and records the new names beside the old rows, and
the next run does nothing. Both installs are written to be run again (`CREATE TABLE IF NOT EXISTS`, `CREATE OR REPLACE`
for the function and the triggers, and an index is only dropped when its stored definition drifted from the
declaration), so the one repeated run changes nothing that is already right. SQLite already used the declaration hash.
