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
`standard_conforming_strings`; on SQLite a backslash is an ordinary character and nothing changes. The same holds for every
other string the PostgreSQL provider writes into a statement as a literal: a JSON key of
[`IndexTerm.JsonKeyOf`](#index-a-json-key-or-search-inside-a-document), a custom-field name, the names inside the
generated reconcile blocks, a comment text, an index-filter text value, the `ESCAPE` character of a hand-built `Like` or
`ILike`, the entity and table text of a soft-delete trash branch and the statement text a block runs with `EXECUTE` are
each one literal, written as an escape string with the backslash and the quote doubled when the text holds a backslash
and as the plain quote-doubled literal otherwise, so the meaning never depends on the setting. A custom-field name
cannot hold a backslash through the public API (its grammar refuses it), so that writer is kept as defence in depth and
is pinned by unit tests that build the node past the grammar, not by an Integration case. PostgreSQL 19 refuses
`standard_conforming_strings = off` on every route (SQLSTATE `0A000`), so on that engine the guarantee is pinned by the
rendered text and by a test that the server refuses the setting. PostgreSQL 16 to 18, which the provider supports, still
allow it, and the real on/off case runs in CI on PostgreSQL 18 (the service `postgres-18`, the class
`PostgresStandardConformingStringsTests`): under `SET standard_conforming_strings` on and off, the index of every JSON
key of the attack set (a backslash, a quote, both, a trailing backslash, a dollar tag, line breaks, text beyond the
Basic Multilingual Plane) is created on the plain path and on the reconcile path, appears in the catalog with the same
key and is read back with the same rows, the results under the two settings are identical, and the library's literal is
the C# text byte for byte on a server below 19. A definition in the catalog is written by the setting of the session
that reads it, so the case reads every definition through one session that has the setting on. PostgreSQL 16 and 17 are
supported and are not run in CI; the 18 leg stands for the range below 19.

On SQLite a decimal value in `InsertData`, `DeleteData` or a view definition is written as quoted text (`'1.10'`), so
it keeps its scale and every digit the way a bound parameter does; on PostgreSQL it stays a bare numeric literal.
On SQLite a flag is written as `1` or `0` in every expression (an index filter, a `WHERE`, a `CHECK`, an `ON`, a
projection, a value of `InsertData`); on PostgreSQL it stays `true` or `false` (see [Partial indexes](#partial-indexes)).

A null array given to `InsertData` or `DeleteData` is an `ArgumentNullException`, and negative zero is written as `0`.
Two limits of the targets are accepted, not worked around: SQLite stores an integer in 64 bits, so a `ulong` above
`long.MaxValue` is read back as a REAL (store it as text or a decimal); PostgreSQL keeps a moment to the microsecond,
so ticks beyond the sixth fractional digit are rounded when the row is stored.

## Change or remove rows by condition

`InsertData` and the column-and-values `DeleteData` cover seed rows. To change or remove the rows that match a condition
(a backfill, a cleanup) use the two set-based members, which write one statement each inside the migration's unit on
PostgreSQL and SQLite and take typed parts only:

```csharp
b.UpdateData("notes",
    [ColumnAssignment.Set("status", ColumnValue.Text("archived")),
     ColumnAssignment.Set("title", ColumnValue.Lower(ColumnValue.Column("title")))],
    ColumnPredicate.And(
        ColumnPredicate.Equal(ColumnValue.Column("status"), ColumnValue.Text("done")),
        ColumnPredicate.IsNotNull(ColumnValue.Column("title"))));
b.DeleteDataWhere("notes", ColumnPredicate.Less(ColumnValue.Column("rank"), ColumnValue.Integer(0)));
```

- **A condition is required.** `UpdateData(table, set, where)` and `DeleteDataWhere(table, where)` have no overload without
  the `ColumnPredicate`, and a null one is an `ArgumentNullException` naming `where`: a forgotten filter in a migration that
  cannot be reverted is the mistake that cannot be undone. To touch every row say so with `ColumnPredicate.Always()`, which
  is written `WHERE true`, so the filter stays visible in the logged text. The `DeleteData(table, column, values)` form (the member of version 0.1.0, which stays the only member of its name)
  that matches a column against a list of values is unchanged, and so is `InsertData`.
- **The right-hand side is a `ColumnValue`** ([name-based predicates and values](#name-based-predicates-and-values)): a
  column, a typed literal (text, integer, decimal, flag, uuid, moment), the null literal (`ColumnValue.NullLiteral()` sets
  NULL), `Now()`, `Lower`, `Length`, `Coalesce`, or a member read from a JSON column with `JsonKeyValue`. No member takes
  statement text, so a caller's text reaches the statement as a typed literal or a quoted name and `'; DROP TABLE t; --` is
  data. Writing a whole JSON document is not supported, and neither are arithmetic, joins, subqueries or a row-count guard.
- **What a row sees.** Every right-hand side reads the row as it was before the statement, so
  `Set("a", Column("b")), Set("b", Column("a"))` swaps two columns. A column is assigned once: a repeat is refused at the call
  by position, and on SQLite, which reads `a` and `A` as one column, an `UpdateData` that assigns both is refused by name
  before the unit begins (PostgreSQL treats them as two columns). A row for which the condition is NULL (a comparison with
  a NULL column, `NOT` of that) is left alone, and a statement that matches no row is a successful no-op.
- **Refused at the call, before any operation is recorded:** a null or empty table, set or column name, a blank name, a
  text with a NUL character or a lone surrogate, a null or empty set, a null element, a repeated column, a null value and a
  null condition.
- **Tables the library keeps for itself** (`schema_migrations` and, on SQLite, `orm_object_markers`) are
  refused with `LibraryOwnedObjectException` before any statement of the unit runs, on the provider's own name rule (ASCII
  case-folded on SQLite, exact on PostgreSQL). Dropping, renaming or changing the tables themselves is not refused; see
  [Changing the library's own tables](#changing-the-librarys-own-tables). `InsertData` and the column-and-values `DeleteData`
  are not refused on those tables, because the runner writes its own migration history through them. The rule lives in the
  migration compile path, so it guards migrations only: the same
  node run through `OrmContext.ExecuteAsync` is not refused. The rule reads the id the provider reports and the serializer it
  forwards, so a wrapper of a shipped provider is covered whatever id it reports and whether or not it forwards a planner (the
  reach and its limits are stated under [Drop a trigger or a function](#drop-a-trigger-or-a-function)). On PostgreSQL a table, a SET column or a column the
  statement reads that is longer than 63 bytes is refused by name, since the server would cut it and address another column.
- **Both are lossy and have no derived inverse.** A migration that holds one writes its own `Down` (which may use the same
  members) or is declared `Irreversible`; `MigrationOps.Audit` reports a `Reversible` declaration with no `Down`, reverting
  one with no `Down` is refused by name, and the generator's scan lists `UpdateData`, `DeleteDataWhere` and `DeleteData` as lossy (`ORMLITE017`).
- **One statement of the unit.** A failure of either op (an unknown column, a violated unique, check, not-null or foreign
  key, a type the engine refuses, a timeout) rolls back every change of the migration and records no version, while earlier
  migrations stay committed. Inside a migration the failure is the driver's own exception (the kind of a migration
  statement is DDL); the same node run through `OrmContext.ExecuteAsync` or a `UnitOfWork` is a write and a violated unique
  constraint is `ConstraintViolationException`. SQLite accepts a text in an integer column by type affinity unless the table
  is `STRICT` or a check refuses it: that is the engine's behaviour and is not normalised.
- **Row counts.** The statement's diagnostic event has the rendered text and `RowsAffected`, the rows the condition
  matched (a row set to its own value counts; rows removed by a foreign key action or changed by a trigger do not). Literal
  values and the condition's literals appear in that text, as `InsertData`'s do, and diagnostics redact parameters only: a
  secret must not be a migration value.
- **A rebuild in the same SQLite unit stops the foreign key actions.** On SQLite a migration that holds a rebuild operation
  (`AlterColumn`, `AddForeignKey`, `DropForeignKey`, `DropConstraint`, `AddCheckConstraint`, `AddUniqueConstraint`, a foreign key action change, or an `AddColumn` that
  SQLite cannot add in place) turns `foreign_keys` off for the whole unit, so a `DeleteDataWhere` or an `UpdateData` with a
  condition in it fires no `ON DELETE` or `ON UPDATE` action. The foreign key check at the end of the unit then rejects
  the migration with an error that names the first violating row, and nothing is changed; PostgreSQL runs the same
  migration and cascades. Put the data operation in a migration of its own, with no rebuild operation.
- **A JSON number read as a SET value is a double on SQLite.** A member read in `JsonValueOrder.Number` that is used as a
  `SET` value is a 64-bit double on SQLite (a limit of the typed JSON terms, ORML-280): a whole number above 2^53 loses its
  low digits without a message (2^53+1 is stored as 2^53), and 7.5 assigned to an integer column stays 7.5 stored as a
  REAL. PostgreSQL stores the exact number and rounds 7.5 to 8 in an integer column. To move an exact whole number, read the
  member in the default text order into a text column.
- **No capability of its own.** A decimal term needs `ExactDecimal` and a JSON member read needs `JsonDocument`, and a
  provider that declares `None` for either refuses the term by name before any statement of the unit runs.

The [demo](../demo/README.md) shows both ops with their row counts in a migration (chapter 17w).

**A node built by hand.** A node assembled by hand and added with `Add` is held to the rules of the builder members that matter for text: a name the
serializer writes without quotes (a `ColumnRef` with `Bare` set, an alias of a `TableRef` or an `AliasRef`) must be a plain name (ASCII letters,
digits and underscore, not starting with a digit, not a reserved word) or the migration is refused by name with an `ArgumentException` before any
statement, and a slot of the `SET` list that is not an `Assignment` is refused too. A `StringLit`, wherever it stands in the node (alone, in a
`Script`, or as the text of a PostgreSQL `PgComment`), is held to what the typed literal members hold a value to: a value with a zero character
(U+0000) or half of a surrogate pair (a lone surrogate) is refused by name (`ArgumentException`, member `StringLit.Value`; a missing value is an
`ArgumentNullException` of the same member) by `DdlCompiler.Validate`, `Render` and `Compile` alike, on both providers, because no SQL text literal can
carry it and the server would store another text. `Add` itself checks nothing; the refusal comes when the migration is validated or rendered. A
well-formed text (quotes, a backslash, non-ASCII text, a whole surrogate pair) is written unchanged. The same holds for every name a hand-built
node holds, whether it declares the name or only looks it up (`DropTable`, `DropColumn`, `RenameColumn`, `AddColumn`, `CreateIndex`, `DropIndex`, `DropView`,
`DropForeignKey`, `DropConstraint`, `AddConstraint`, `DropTrigger`, `DropFunction`, `AlterColumn`, a `TableRef` or `ColumnRef` of a `PgComment` or a data statement): a NUL or a
lone surrogate in it is refused by `Validate` with an `ArgumentException` named by the node and the kind of the name (`DropTable.table`), on SQLite as well as
PostgreSQL, and before the length rule. `Validate` holds the name members of `AddForeignKey`, `ForeignKeyDef`,
`ConvertForeignKeyAction`, `ConvertToLiveOnlyIndex`, `SoftDeleteColumn`, `SoftTrashBranch`, `NextValue` and of the
PostgreSQL nodes listed under Provider-realised nodes, below, the same way. The string members of the `Sqlite*` nodes
that the serializer writes as a quoted name or a string literal are refused at `Compile` by the SQL writer
(`ArgumentException`, parameter `identifier` or `value`), not at `Validate`.

**Every name is held to the identifier limit (ORML-407).** On a provider that states one (PostgreSQL: 63 bytes in UTF-8;
SQLite states none) `DdlCompiler.Validate`, `Render` and `Compile` refuse a name over the limit with
`IdentifierTooLongException`, before any statement of the run, whether the node declares the name, drops the object or
only refers to it: the server would cut the name and address another object that starts with the same bytes.
`StatementCompiler.Compile` refuses it too, for every `StatementKind` and for a node that is not a data statement. The
PostgreSQL serializer used on its own, and `Lower` followed by it, are checked independently: a quoted name or a name
written bare is refused with the kind `identifier`, and a name that becomes a catalogue lookup key with its own kind.
A `Down` that drops, renames or refers to an object by a long name must name it as the server stored it. The server cuts
at a character boundary, so a cut multibyte name may be shorter than 63 bytes: read it from the catalogue.
`ANALYZE`, `REINDEX`, `RefreshMaterializedView` and the PostgreSQL catalog comment reads refuse such a name as well.
`BareLit` and `RawSql` are written as they stand,
by design (a numeric `InsertData` value and `Raw`); the one exception is the default of a hand-built `AlterColumn`,
which accepts a `BareLit` only as a plain finite number (ORML-399, see [Change a column](#change-a-column)).
The typed statement executor (`ExecuteAsync` of an `UpdateData`, `DeleteDataWhere` or `InsertSelect` node) applies the
same identifier limit and, on SQLite, the same refusal of `a` and `A` as one column that a migration does (the owned-table rule stays migration-only). **Known limits:** a null filter or null slot of
a hand-built node is a `NullReferenceException` and an empty assignment list renders an empty `SET`, and a predicate folded from tens of thousands of
operands is walked recursively and can overflow the stack. Build the operation with the builder members, whose argument checks cover these.

## Insert rows from a select

`InsertData` writes literal rows and `From<T>()` binds to entity classes, which a historical migration must not depend on.
To fill a table from other tables by name (a backfill) use `InsertSelect` with a `SelectSource`. It writes one
`INSERT ... SELECT` inside the migration's unit on PostgreSQL and SQLite and takes typed parts only:

```csharp
b.InsertSelect(
    "roster", ["person_id", "label", "uid"],
    SelectSource.From("people", "p")
        .LeftJoin("teams", "t", ColumnPredicate.Equal(ColumnValue.Column("t", "id"), ColumnValue.Column("p", "team_id")))
        .Select(
            ColumnValue.Column("p", "id"),
            ColumnValue.Coalesce(ColumnValue.Column("t", "name"), ColumnValue.Text("(no team)")),
            ColumnValue.NewUuid())
        .Where(ColumnPredicate.IsNotNull(ColumnValue.Column("p", "city")))
        .Distinct(),
    conflictKey: ["person_id"]);
```

- **The source.** `SelectSource.From(table, alias)` starts it; `InnerJoin(table, alias, on)` and `LeftJoin(table, alias, on)` add
  any number of joins; `Select(terms)` is the projection (exactly once), `Where(predicate)` the filter (at most once; no
  filter inserts every row) and `Distinct()` inserts each distinct projected row once (at most once). The value is
  immutable (every method returns a new one, so a source can be reused) and no member takes statement text or a node.
- **Aliases.** Every table of a source needs an alias, and a column of it is named with `ColumnValue.Column(alias, name)`, written
  `alias."name"`. The alias is the one name the statement writes unquoted, so it must be a plain name (letters, digits and
  underscore, not starting with a digit) that is not a reserved word, and two aliases of one source may not be equal ignoring
  ASCII case (a self-join uses two). The check is stricter than the engines on purpose; a qualifier that names no alias is the
  engine's error and the unit is rolled back.
- **Joins.** The condition is a `ColumnPredicate`, so one join can test several columns and a literal. Put a condition on the
  joined side of a left join in `on`, not in `Where`, which would drop the rows with no match and make it an inner join;
  `ColumnPredicate.Always()` as the condition is a cross join. A left join keeps a source row that has no match and projects
  NULL for the joined side.
- **The terms** are every `ColumnValue` ([name-based predicates and values](#name-based-predicates-and-values)): a column, a
  typed literal, the null literal, `Now()`, `Lower`, `Length`, `Coalesce`, a member read from a JSON column and the new
  `NewUuid()`. The projection fills the target columns by position, so the two counts must match: a count mismatch, a
  projection that was never given, a null or empty column list, a repeated column, a blank name or one with a NUL character or lone
  surrogate, and an empty conflict key are refused at the call by the name of the argument, before any operation is
  recorded. A target column left out takes its default or identity value.
- **No cast and no coercion.** The value a term yields in a `SELECT` on a provider is the value that is inserted, and the engine's
  typing stands. The providers differ, and the differences are the engine's, recorded by the Integration tier: PostgreSQL
  reads an untyped literal against the target column, so a text, uuid or moment literal reaches a column of its type, but
  under `Distinct()` it reads the literal as text first, so a uuid, a moment or the null literal into a column that is not text
  is refused (`datatype_mismatch`) and the unit is rolled back; put such a value in a column of the source, or leave
  `Distinct()` out. A text that is no number into an integer column is refused by PostgreSQL and stored as it is by SQLite, by
  type affinity, unless the table is `STRICT` or a check refuses it. A decimal literal and a decimal column copy with their
  digits and scale, and a JSON document column copies to a JSON column unchanged. A JSON member read in `Number` or `Boolean`
  order is the same text on each engine as in any other projection (a double on SQLite, see
  [Change or remove rows by condition](#change-or-remove-rows-by-condition)).
- **`NewUuid()`** is a new random version-4 uuid for each row, as canonical lower-case text: `gen_random_uuid()` on PostgreSQL;
  SQLite has no uuid function, so its provider writes an expression over its core functions (`randomblob`, `hex`, `substr`,
  `random`) that is evaluated per row. It needs the `GeneratedUuid` capability (Native on PostgreSQL, Emulated on SQLite,
  [providers](providers.md)); a provider that states `None` refuses it by name before any statement, and `ORMLITE016` reports the
  call at build time. It is also a term for `UpdateData`.
- **Conflict.** With `conflictKey` a source row whose key already exists in the target is skipped (`ON CONFLICT (...) DO NOTHING`)
  and the others are inserted; the key must be a unique index or the primary key of the target, otherwise the engine refuses
  the statement and the unit is rolled back. It needs `Upsert`, which both providers hold, and SQLite gets the always-true filter
  (`WHERE true`) its grammar needs after a select that has none, so a source with joins or no filter parses; PostgreSQL's
  text carries none. There is no do-update form. Without a key the op is a plain insert and a duplicate is the engine's error.
- **Identity.** A named identity column takes the projected value (an explicit value is accepted); the PostgreSQL sequence behind it is
  not advanced, as for a raw explicit key, so a later insert that leaves the column out can collide with one of the explicit
  values, while SQLite goes on from the largest key. A column the engine will not write (a generated column) is the engine's error.
- **Tables the library keeps for itself** (`schema_migrations` and, on SQLite, `orm_object_markers`) are refused as the
  target with `LibraryOwnedObjectException` before any statement of the unit runs, by the one rule that
  [UpdateData and DeleteDataWhere](#change-or-remove-rows-by-condition) use (ASCII case-folded on SQLite, exact on PostgreSQL). Such a
  table may be a source. Changing the tables themselves is a separate matter: see
  [Changing the library's own tables](#changing-the-librarys-own-tables). On PostgreSQL every name the statement writes (the target, its columns, the source tables, the aliases and every column read) over 63
  bytes is refused by kind before any statement, and SQLite refuses target columns or a conflict key that name `a` and `A`.
- **Unknown, with no derived inverse.** The op only adds rows and the identity of the copied rows is not recorded, so a migration that
  holds one writes its own `Down` (for example a `DeleteDataWhere` by condition) or is declared `Irreversible`; `MigrationOps.Audit`
  reports a `Reversible` declaration with no `Down`, and the generator's scan lists `InsertSelect` (`ORMLITE017`).
- **One statement of the unit.** The op runs in declared order, so `AddColumn`, `InsertSelect` and `AlterColumn` with `SetNotNull()`
  in one `Up` leave the rows and the constraint (the SQLite rebuild keeps the rows), and a later migration version sees the rows
  of an earlier one. A failing row (not null, unique, check, a type the engine refuses) rolls back every change of the
  migration and records no version; inside a migration the failure is the driver's own exception (the kind of a migration
  statement is DDL), while the same node run through `OrmContext.ExecuteAsync` or a `UnitOfWork` is a write and a violated unique
  constraint is `ConstraintViolationException`.
- **Row count.** The migration returns nothing; the statement's diagnostic event carries the rows inserted in `RowsAffected` (rows
  skipped by the conflict clause are not counted), and `OrmContext.ExecuteAsync` of the node returns it.

The [demo](../demo/README.md) shows a backfill with a left join, `Distinct()`, `NewUuid()`, a conflict and a refused library table
(chapter 17x).

**The alias.** The alias of a hand-built `TableRef` inside an `InsertSelect` is held to the plain-name rule above on the migration path; `SelectSource`
accepts plain names only.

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

**An ambient `TransactionScope` is not supported.** Start runs, reverts and schema-diff applies outside one: the library
does not handle it, and on PostgreSQL the connection of a run enlists in it, as Npgsql does by default. Measured on
PostgreSQL inside a scope:

- While another session holds the run lock, `MigrationRunner.RunAsync` and `RevertAsync` throw `PostgresException`
  `2D000` (`invalid transaction termination`), and `SchemaDiffFixtureRunner.RunAsync` throws `SchemaDiffException`
  (`ProviderFailure`) with that error inside.
- With a migration pending, `MigrationRunner.RunAsync` throws `InvalidOperationException` (`A transaction is already in
  progress; nested/concurrent transactions aren't supported.`) and the migration is not applied.

No other case inside a scope is tested, SQLite included.

`IMigrationUnit.PlanAsync` is public, and a caller that calls it without the runner is held to the same rules: each unit
validates the operation with `DdlCompiler.Validate` before it reads the catalogue (the SQLite unit also with the checks of its
planner's `Validate`). An operation that only the SQL writer refuses is refused as before, by the writer or by the name check
of the catalogue read.

### What the runner refuses by capability

`MigrationRunner.ApplyAsync`, `RunAsync` and `RevertAsync` hold every operation of a migration (a nested one, in a `Script`
or a child node, included) to the capabilities of the provider you give them, right after that provider's planner has validated
it (so an argument error of a hand-built node, which the planner names first, still comes first). An operation whose
capability the provider states as `None` is refused with `CapabilityNotSupportedException`
naming the provider, the operation and the capability, and a provider that does not state it refuses the operation by name
before any statement of the migration runs. This holds for a provider that wraps another one and forwards its `Planner`: the
forwarded planner validates against the provider it was built for, so a wrapper that states `AlterConstraint` as `None` would
otherwise still have `AddForeignKey`, `DropForeignKey` and `ConvertForeignKeyAction` run. `ApplyAsync` and `RevertAsync`
refuse before they open a connection, so nothing is executed. `RunAsync` reads the history table first, because the
migrations still to run are only known then, so it opens the connection and creates the history
table before it refuses; it refuses before the first statement of the first pending migration and before any migration is
recorded, and it checks only the pending migrations, so a migration that is already applied is neither rendered nor refused.
The check is the capability rule alone: the identifier and raw-SQL scope rules stay with the provider's own planner, so a
wrapper that runs a `Raw` scoped to the provider it forwards to keeps running. The owned-object rule is not part of this check
and does not stay with the planner either: for a provider that hands out a planner the runner holds the operations to it
itself, before the planner sees them (a provider that hands out none is held by the statement planner the runner builds; see
[Drop a trigger or a function](#drop-a-trigger-or-a-function)). The two shipped providers state
the capabilities they hold, so nothing changes for them; a provider written elsewhere whose planner validated against another
provider's capabilities is now refused where it ran the operation before.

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

A command of the connection whose caller assigned a `CommandTimeout` keeps it, in either order of the timeout and the text.
Only a command with no assigned timeout whose text starts with `BEGIN`, `COMMIT`, `END` or `ROLLBACK` takes the lock wait
(the driver's own commands for the unit's transaction are such commands); any other text keeps the statement timeout.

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

For an existing database, write a new, explicitly versioned migration using `AddForeignKey` (or `AddForeignKeyWithActions` or `AddCompositeForeignKey`) (and an appropriate
`Down`, where reversible; the [actions and column lists](#foreign-key-actions-and-several-columns) it takes are described
below). The [relations tutorial](relations.md#keep-the-explicit-migration-route) shows this
manual route. Check existing rows against the target key and resolve orphan rows before applying the constraint;
`SetNull` is meant for a nullable local column (the database does not check that when the key is added, and deleting a parent row fails later over a `NOT NULL` column). Review the generated operations and your recovery plan before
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

### Foreign key actions and several columns

`MigrationBuilder` adds a foreign key under three names: `AddForeignKey` (five strings, the member of version 0.1.0),
`AddForeignKeyWithActions` (one column, with `onDelete`, `onUpdate` and `ifNotExists`) and `AddCompositeForeignKey` (lists of
columns, with the same three). Each adds one named constraint. The derived `Down` of a migration that holds an unguarded
add is `DropForeignKey(name, table)`, so a migration made of such adds (and other reversible operations) needs no `Down`
of its own. An add with `ifNotExists` has no derived inverse (whether it added the key is decided when it runs), so a
migration that holds one writes its own `Down`; see
[conditional constraints](#conditional-constraints-add-if-absent-drop-if-present).

```csharp
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;   // ReferentialAction

b.AddForeignKey("fk_books_author", "books", "author_id", "authors", "id");                      // as before
b.AddForeignKeyWithActions("fk_books_author", "books", "author_id", "authors", "id",
    ReferentialAction.Cascade);                                                                // ON DELETE CASCADE
b.AddForeignKeyWithActions("fk_books_author", "books", "author_id", "authors", "id",
    onDelete: ReferentialAction.SetNull, onUpdate: ReferentialAction.Cascade);                 // both actions
b.AddCompositeForeignKey("fk_lines_pair", "lines", ["a", "b"], "pairs", ["a", "b"],
    ReferentialAction.Cascade);                                                                // two columns
```

- `AddForeignKey` is the five-string member of version 0.1.0 and stays as it was: it is the only member of that name, so
  its method group has the natural delegate type and a lookup by name alone finds one method. `AddForeignKeyWithActions`
  adds `onDelete`, `onUpdate` and `ifNotExists` after the five strings; `AddCompositeForeignKey` takes `IReadOnlyList<string>`
  for the columns and the referenced columns (an array, a list or a collection expression) and the same three. Every call
  that compiled against 0.1.0 still binds to the same member, including one that passes an untyped `null` for the column and
  the referenced column (which binds to the five-string member and is refused there when it is called, see the `null`
  bullet below).
- An action left out (`null`, the default) is not written, so the database's default, `NO ACTION`, applies. Either
  action may be given alone. `ReferentialAction` has `NoAction`, `Restrict`, `Cascade` and `SetNull`; a value that is none
  of them is refused by name, before any statement runs.
- Existing rows must already have a parent (or a `NULL`) in the referenced table: the database refuses the constraint
  otherwise, and the migration's unit is rolled back. `SetNull` is meant for a nullable column in the child table, but
  neither engine checks that when the key is added: a `SetNull` key over a `NOT NULL` column is accepted, and the
  `NOT NULL` failure comes later, when a parent row that has children is deleted.
- Two or more columns: the lists must have the same length, the column at each position references the referenced column
  at the same position, and the referenced columns need a unique index or a primary key over exactly them. The builder declares
  composite keys of its own: declare the referenced columns as a table's `PrimaryKey(...)` or `Unique(name, ...)` when
  the table is created, or add a unique constraint to the existing table with `AddUniqueConstraint` (see
  [Table constraints](#table-constraints-unique-and-composite-keys)). A row whose
  columns match only part of a parent's key is refused by the database (PostgreSQL error 23503, SQLite constraint
  `FOREIGN KEY`); a row with a `NULL` in any of the columns is not checked, on both engines.
- A `null` list is refused as `ArgumentNullException` for that parameter, an empty list as `ArgumentException` naming the
  key, and two lists of different lengths as `ArgumentException` naming the key and both counts (an empty referenced list
  beside a non-empty one is this last case); a `null` element of either list is refused as `ArgumentNullException` naming the
  key and the position. Each is refused when the method is called, before an operation is added, so the
  migration's unit never begins and nothing is recorded.
- Every member refuses a `null` name, table, referenced table, column and referenced column the same way: at the call, as
  `ArgumentNullException` naming the parameter (`name`, `table`, `refTable`, `column`, `refColumn`), before an operation is
  added. The two single-column members used to take such a `null` and fail only when the migration ran (`ColumnRef.Column is
  null`), so no migration that ran could depend on it; the call now fails where the `null` is written. No signature and no
  binding changes: a call with an untyped `null` still binds to the same member, and that member refuses it. These
  null refusals carry the parameter name only; the refusals of an action that is not a `ReferentialAction`, of an empty
  list, of lists of different lengths and of a `null` list element name the member that was called
  (`AddForeignKeyWithActions` or `AddCompositeForeignKey`) in their message.
- **Names of the members that gained an overload after 0.1.0.** `AddForeignKeyWithActions`, `AddCompositeForeignKey`,
  `DropForeignKeyGuarded` and `DeleteDataWhere` were never released under their old names (`AddForeignKey`, `DropForeignKey`
  and `DeleteData`, each of which had one member in 0.1.0 and still has exactly that one). Code written against 0.1.0
  sees no change, in source or in binary. A build against `main` between 0.1.0 and this change that called the long, the
  guarded or the predicate forms under the old names must edit those calls; the compiler names every miss.
- `ON UPDATE` is written as given and read back from the catalog; the library does not test what an engine does when a
  referenced key changes, which is the engine's own behaviour.
- On SQLite the constraint is added by [rebuilding the table](#provider-behavior-during-schema-changes) from its catalog
  entry, which keeps both actions and every column of the key, and which refuses to commit while a row has no parent. A
  rebuild for a later change to the same table keeps the key and its actions.
- The operation needs the `AlterConstraint` capability, as `DropForeignKey` does. PostgreSQL has it natively and SQLite
  by the rebuild. A provider that does not state it refuses the operation by name before any statement of the migration
  runs, and the build reports it for a project that names such a provider (ORMLITE016).

### Converting a key's delete action

`ForeignKeyActionDdl.Up` and `Down` (the `ConvertForeignKeyAction` operation, which the generated migrations of the
[relation attributes](relations.md) use) change the delete action of a key that exists, between `NO ACTION` or `RESTRICT`
and `CASCADE` or `SET NULL`.

- The key is rewritten from the columns, the referenced table and the referenced columns **the operation names** (the stored key's are not read or compared) and its actions, and **keeps the update action it has**:
  PostgreSQL reads it from the catalog, SQLite from the stored table text. The `onUpdate` parameter of `Up` and `Down`, and
  `ConvertForeignKeyAction.OnUpdate`, are validated (`NO ACTION` or `RESTRICT`) and then **ignored**: converting a key that
  carries `ON UPDATE CASCADE` with `onUpdate` `RESTRICT` leaves `CASCADE`. The parameter stays for source compatibility; an
  absent key is not touched either, whatever it says.
- A conversion that would rewrite a key it cannot write faithfully is **refused by name** instead of changing the key
  silently, on both providers, before the key is touched: a key with `MATCH FULL`, one that is `DEFERRABLE` (either initial
  mode), a `NOT VALID` one on PostgreSQL, and one whose update action is `SET DEFAULT`. The library cannot create any of these (the builder has no member
  for `MATCH`, `DEFERRABLE`, `NOT VALID` or `SET DEFAULT`), so only a key made outside it is affected. SQLite also refuses a key a
  column declares inline (`CONSTRAINT fk REFERENCES ...`), because the table rebuild replaces table-level keys only
  (PostgreSQL converts it), and a key whose delete action is `SET DEFAULT` (PostgreSQL converts that one: the delete action is
  the one being replaced); an inline key whose delete action is already the target is left alone. On PostgreSQL the key of a
  partition, inherited from the partitioned parent, is refused by PostgreSQL itself (`cannot drop inherited constraint`)
  when it is plain, before any change; one that also carries `MATCH FULL`, `DEFERRABLE` or `NOT VALID` is refused by the
  library first (the named error below). Convert the parent's key, the partitions follow. PostgreSQL raises an error naming the
  key and the table, inside the migration's unit; SQLite raises `NotSupportedException` naming the table, the key and the
  property it found, while the migration is planned, before any statement runs. Rewrite such a key with a migration of
  your own (`MigrationBuilder.Raw`). A conversion whose delete action is already the target does nothing on PostgreSQL and
  refuses nothing, whatever the key carries; SQLite also refuses a key it cannot read (`SET DEFAULT` on either action) when
  the delete action is already the target.
- PostgreSQL locks the table (`ACCESS EXCLUSIVE`, which the replacing `DROP CONSTRAINT` takes anyway, under the
  five-second `lock_timeout` of the block) only in the branch that rewrites, and reads the update action and the checks above
  once after the lock, so the key that is read is the key that is replaced. A conversion that changes nothing locks nothing.
- What counts as a plain key is the one definition of the [schema observation](#development-schema-sync) too: `MATCH
  SIMPLE`, not deferrable, validated on PostgreSQL; no `MATCH` and no `DEFERRABLE` clause (a `NOT DEFERRABLE` one is fine)
  on SQLite.

## Add custom fields to an existing table

A `CustomFields` property of a new table is part of the generated baseline. To add [custom fields](entities.md#custom-fields) to
a table that already holds rows, write the existing typed operation in a migration of your own, with the same column name the
property maps to (`fields`, or the name `[Column]` gives it):

```csharp
[Migration("0200_customer_fields", Reversibility.Reversible)]
public sealed class CustomerFields : Migration
{
    public override void Up(MigrationBuilder b) => b.AddJsonbColumn("customers", "fields", nullable: false);
    public override void Down(MigrationBuilder b) => b.DropColumn("customers", "fields");
}
```

`nullable: false` makes the column `NOT NULL` with the empty object as its default (the column is `jsonb` on PostgreSQL and JSON
text with `CHECK (json_valid(...))` on SQLite), so every old row holds `{}` and reads an empty bag. The development schema
diff does not add this column for you: it treats it as it treats every JSON column and reports it for a manual migration.

### Index a custom field

`IndexTerm.CustomFieldOf<T>(entity, name, descending = false)` indexes one [custom field](entities.md#custom-fields) of an entity, so
that a query that filters or orders by it with [`Db.CustomField<T>`](queries.md#filter-and-order-on-a-custom-field) can use the
index. The entity descriptor names the hidden custom-fields column, `T` is the type the query compares the field as, and the
term is written as the read the query writes for that field and type: the same node, the same serializer, the field name a
quoted literal on both providers (a bound name would never match an index expression). A migration therefore never names the
column's JSON expression, and the index and the query cannot drift apart: a unit test holds the index expression equal to the
text of the query on both providers, for every type.

```csharp
var customers = EntityDescriptor.Of("Customer", "customers", true)
    .Property("Id", "id", ColumnType.Uuid, false, true)
    .Property("Fields", "fields", ColumnType.Json, false, false)
    .JsonColumn("Fields", CustomFields.Writer);

b.CreateIndex("ix_customers_tier", "customers", IndexTerm.CustomFieldOf<string>(customers, "tier"));
b.CreateUniqueIndex("ux_customers_code", "customers", IndexTerm.CustomFieldOf<string>(customers, "code"));
```

The migration holds the descriptor (not a typed lambda), so give it the one the entity registers, or describe the column as the
sample does. `CreateIndex`, `CreateUniqueIndex` and the multi-term overloads take the term unchanged, so it composes with a plain
column, another custom field, a method and a null placement; the derived inverse of the index is `DropIndex`, and a reconcile
(`ReconcileIndex`) compares the field and the read kind as it compares any term. `T` is one of the nine comparable types and the
nullable form of each; the type decides how the field is read:

| `T` | Read as | PostgreSQL | SQLite |
| --- | --- | --- | --- |
| `string`, `Guid`, `DateOnly` | text, in byte order (`COLLATE "C"` on PostgreSQL) | created | created |
| `int`, `long`, `decimal`, `double` | a number | created | created |
| `bool` | a flag | created | created |
| `DateTimeOffset` | an instant | refused by name (`TypedJsonKeyIndex`) | created |

Notes and limits:

- **Instant on PostgreSQL.** The instant read goes through a stable `timestamptz` cast, which an index expression cannot hold, so
  a unit that indexes a `DateTimeOffset` field is refused by name before any statement of it runs (`CapabilityNotSupportedException`,
  `TypedJsonKeyIndex`), and the build refuses the call (`ORMLITE016`) when `OrmLiteProviders` names PostgreSQL. A call whose type
  argument is a type parameter of your own generic method without a reference-type constraint (`where T : class` or a class
  type rules a `DateTimeOffset` out) could be a `DateTimeOffset`, so the build warns (`ORMLITE063`) for a
  project that names PostgreSQL; close the type, or guard the call and suppress the warning. A query on such a
  field scans. SQLite indexes it (`orm_json_field` is deterministic). An index over the whole column for containment is the
  existing `IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment)` on the column.
- **Nulls placement.** PostgreSQL honours it: a descending index that serves `OrderByDescending`, which sorts NULLs last, is written
  `DESC NULLS LAST`. SQLite refuses `NullsFirst` and `NullsLast` by name (`IndexNullsOrdering`), so there the index serves filters and
  ranges and the engine orders by its own rule.
- **Decimal on SQLite.** A SQLite custom-field number is read as an IEEE double (`orm_json_field` with kind `number`), and the index
  inherits it: a `decimal` field holds a double there, so values that differ past about 15 to 17 significant digits are one key,
  and a unique index over a `decimal` field is unique at that precision. See [Provider capabilities](providers.md#differences-from-postgresql).
- **Lower and Collate** are refused with an `ArgumentException`: the read carries its own comparison, and an index with another
  collation would not match the query. `Collate` throws at the call (parameter `collation`); a `Lower` or `Collation` set by a
  `with` expression is refused when the node is built.
- **A bad name or type** is refused where the call is written: a name outside `[A-Za-z_][A-Za-z0-9_]{0,62}` is an `ArgumentException`
  (and `ORMLITE060` at a constant name), a `T` outside the nine a `NotSupportedException` (and `ORMLITE060`), a null entity, an entity
  without a custom-fields column and an entity that describes the `CustomFields.Writer` on two columns (a descriptor built by hand;
  the generator refuses a second bag with `ORMLITE057`) an `ArgumentException`, the last one naming both columns. No new public
  member takes SQL text. `ORMLITE060` and `ORMLITE016` look at the library's own `IndexTerm` and `Db` only: a type of yours that
  reuses the full name `Neemle.OrmLite.IndexTerm` is not checked.
- **The table is yours.** The term is not tied to a table, so the builder cannot check that the table argument is the entity's; a
  wrong table is the engine's error.
- **Index creation locks the table** as any other index does; on PostgreSQL an index can be built without blocking writes
  instead (see [Build an index without blocking writes](#build-an-index-without-blocking-writes-postgresql)).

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
A table that exists is compared by its key as a list of columns, so a composite key is read part by part: identical
composite keys are no difference, and a column more, a column fewer or another order in the model's key is a
`KeyOrConstraintChange` on each column whose key position differs. A table that does not exist and has a composite key is
not created by schema diff (`unsupported-declared-effects`); the baseline or a manual migration creates it.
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
`REFRESH MATERIALIZED VIEW name`; an error from the server (for example the view does not exist) propagates as is. A
view name over 63 bytes on PostgreSQL is refused first with `IdentifierTooLongException` (kind `view`), since the server
would cut it and refresh the view that starts with the same bytes.

SQLite has no materialized views (capability `MaterializedView=None`): a project that lists it and writes `new ViewDefinition(...) { Materialized = true }` or `AsView` of a `[View(Materialized = true)]` type at a `CreateView`, `ReplaceView`, `CreateViews` or `DropViews` call fails to build with `ORMLITE016`; a definition held in a variable is not read by the build and is refused at run time, as is every other way to reach it. A migration that creates or drops one and a
refresh are refused with `CapabilityNotSupportedException`: the refresh and `MigrationRunner.ApplyAsync` before any
I/O, a versioned `MigrateAsync` run before a migration statement, after it has created its `schema_migrations` history
table. A refresh on a `ForReads()` context is refused too. PostgreSQL has no
`CREATE OR REPLACE MATERIALIZED VIEW`; `ReplaceView` of a materialized view reaches the server, which refuses it, so
drop and create it instead. The runnable case is the demo's
[`materialized-views` case](../demo/README.md#materialized-views).

## Table and column comments

`SetTableComment(table, comment)` and `SetColumnComment(table, column, comment)` set or replace the comment the database keeps
for a table or one of its columns; a `null` comment removes it. The comment is a value: the provider writes it as a string
literal (a quote is doubled, a backslash is escaped), so a comment may hold quotes, backslashes, newlines, non-ASCII text,
`$` signs or something shaped like a second statement and stays one comment. The members take no statement text. Whitespace-only
text is a text.

What is refused, and where. The builder call names the parameters `table`, `column`, `comment` and, for the text of a
`PriorComment`, `previous`; a node built by hand (`SetComment`) names the fields `Table`, `Column`, `Text` and `Prior` for the
same things. At the call the builder checks the text; for a hand-built node `MigrationBuilder.Add(Node)` checks nothing and the
same checks run at `DdlCompiler.Validate`, `Render` and `Compile`, which refuse alike. An empty text is refused by name: the
server reads an empty comment as a removal, so it would delete what you meant to set; pass `null` to remove. So is a text, a
table name or a column name that holds a zero character (U+0000) or half of a surrogate pair (a lone surrogate): no SQL literal
can carry either, so the server would store or address another text than the one you wrote (`ArgumentException`; a whole
surrogate pair, an emoji, is a text). A table or column name longer than the provider keeps (63 bytes on PostgreSQL) is
refused too (`IdentifierTooLongException`, by `Validate`, `Render` and `Compile`, not at the call), because the server would
cut it and address another object.

```csharp
public sealed class DocsComments : Migration
{
    public override void Up(MigrationBuilder b) => b
        .CreateTable("docs", t => t.Column("id", ColumnType.Int64, nullable: false, primaryKey: true).Column("title", ColumnType.Text))
        .SetTableComment("docs", "one row per published document", PriorComment.Absent)
        .SetColumnComment("docs", "title", "the title as published", PriorComment.Absent);
}
```

Read a comment back with the schema catalog: `TableCommentAsync(table)` and `ColumnCommentAsync(table, column)` return the
stored text, or `null` when the object has no comment or does not exist (`TableExistsAsync` and `ColumnsAsync` tell those
apart). On PostgreSQL a name that is null, empty or holds a zero character or a lone surrogate is an
`ArgumentException` before the query is sent; the SQLite catalog checks no name and answers `null` (see below).
Obtain the catalog with `provider.CreateCatalog(connection)`. The table read answers for tables only (ordinary and
partitioned: for a view it answers `null`, because the comment a view has is the library's marker, which `ViewAsync` reads),
whereas the column read does not filter by the kind of relation. Comments are not part of the schema diff.

**Reversibility.** A comment op has no inverse unless you say what the comment was: without it the op is classified
`Unknown`, a migration that holds it has no derived `Down`, and `MigrationOps.Audit` reports a migration declared
`Reversible` without a `Down` of its own. The overloads that take a `PriorComment` make the op reversible: pass
`PriorComment.Absent` when the object is known to have no comment (a table or column the same `Up` creates; the derived
`Down` removes the comment first and then drops the table), or `PriorComment.Was("old text")` when you know the text being
replaced or removed. The inverse swaps the new text and the prior one, so a derived `Down` puts the prior state back.

**PostgreSQL** stores the comment natively (`ObjectComment=Native`). Two things to know. The text is part of the statement
the runner sends (PostgreSQL has no bind parameter for it), so it appears unredacted wherever a statement is recorded and
in a server error that quotes it: a comment is no place for a secret. And the library keeps its own markers as comments:
on a table with `[SoftDelete]` the `deleted_at` column's comment is the migration version that added it. Setting or
removing that comment replaces the marker, after which the soft-delete migration's `Down` leaves the column and its rows
in place instead of dropping the column; nothing is lost, and the column stays until you drop it yourself. The library
does not guard against this: the marker has no shape that tells it from your text. Views: `SetTableComment` on a view or a
materialized view is refused by the server (`"v" is not a table`; the unit rolls back), but `SetColumnComment` on a column of
a view or a materialized view is accepted by PostgreSQL and `ColumnCommentAsync` reads it back.

**SQLite** stores no comment (`ObjectComment=None`), so a comment op is refused with `CapabilityNotSupportedException`
naming the provider, the node and the capability. The refusal comes before any migration statement: `ApplyAsync` refuses
before any I/O, and a versioned `MigrateAsync` or `RunAsync` validates every pending migration after it has created the
`schema_migrations` history table and before the first migration statement, so a comment in the second pending migration
stops the first from being applied too. A migration that must run on both providers builds its operations from the
provider it will run on (`db.Provider`) and guards the call at run time; in a project that lists SQLite the guard alone
does not build (`ORMLITE016` is an error at the call), so the example writes the `#pragma` as well:

```csharp
static IReadOnlyList<Node> Docs(ISqlProvider provider)
{
    var b = new MigrationBuilder(provider)
        .CreateTable("docs", t => t.Column("id", ColumnType.Int64, nullable: false, primaryKey: true));
    // The build refuses the call below in a project that lists SQLite (ORMLITE016); the guard is the run-time half.
#pragma warning disable ORMLITE016
    if (provider.Capabilities.Of(Capability.ObjectComment) != Support.None)
        b.SetTableComment("docs", "one row per published document", PriorComment.Absent);
#pragma warning restore ORMLITE016
    return b.Nodes;
}

await MigrationRunner.RunAsync(db.DataSource, db.Provider,
    [MigrationContribution.Of("0100_docs", Reversibility.Reversible, Docs(db.Provider))]);
```

`ORMLITE016` holds the same line at build time: a project that lists SQLite in `OrmLiteProviders` (or references the SQLite
package) fails to build at every `SetTableComment` and `SetColumnComment` call, with the member, the capability and the
provider in the message, whatever runtime guard surrounds the call. A project that lists both providers therefore calls
them only under `#pragma warning disable ORMLITE016`, around a call guarded at run time as above; the other way is to put the
commenting migrations in a project that names only providers that store comments. The SQLite catalog answers `null` to both
reads, which is true: there is no comment.

A third-party `ISchemaCatalog` written before comments existed does not implement the two reads; its default refuses with
a `NotSupportedException` naming the catalog and both members, and says to implement or forward `TableCommentAsync` and
`ColumnCommentAsync`, instead of answering `null` for a database full of comments, so a decorating catalog forwards both
members (asking `Capabilities.Of(Capability.ObjectComment)` is no remedy: it says what the provider stores, not what the
catalog implements).

Every PostgreSQL catalog read holds the names it is given to the same limit as a migration (`TableCommentAsync`,
`ColumnCommentAsync`, `TableExistsAsync`, `ViewAsync`, `ColumnsAsync`, `IndexesAsync`, `ForeignKeysAsync` and
`ConstraintAsync`): a table, view, column or constraint name over 63 bytes in UTF-8 (the bytes, not the characters) is
refused with `IdentifierTooLongException` (kind `table`, `view`, `column` or `constraint`) before the query is sent,
because `to_regclass`, and a name compared as the catalog type `name`, cut it at 63 bytes and would answer for another
object that starts with the same bytes; a name of exactly 63 bytes is read. A NUL or a lone surrogate in a name is an
`ArgumentException` named `table`, `view`, `column` or `name`, and it is reported before the length.

## Drop a trigger or a function

```csharp
b.DropTrigger("accounts", "tr_accounts_immutable");   // DROP TRIGGER IF EXISTS "tr_accounts_immutable" ON "accounts"
b.DropFunction("tr_accounts_immutable");              // DROP FUNCTION IF EXISTS "tr_accounts_immutable"()
```

`DropTrigger(table, name, ifExists = true)` and `DropFunction(name, ifExists = true)` drop an object the application
made itself (the legacy `tr_*_immutable` trigger and function pair of a database is the typical case). With `ifExists`
(the default) an object that is not there is not an error; with `false` a missing one fails and rolls the unit back.
Neither takes statement text: the bodies of triggers and functions are application logic and stay in a `Raw`
migration of your own.

- **A function is named by its name alone.** `DropFunction` drops the function that takes no argument (the empty
  parentheses are part of the statement), so an overload `f(int)` stays. The name is one identifier resolved on the
  search path; a dotted name is one identifier, not a schema and a name. There is no `CASCADE`: a function a trigger
  still uses fails with the server's dependency error and the unit rolls back, so drop the trigger first, in the same
  unit (`b.DropTrigger("accounts", "tr").DropFunction("tr_fn")`).
- **PostgreSQL** takes `ACCESS EXCLUSIVE` on the table while a trigger is dropped: declare `LockTimeout` on the migration.
- **SQLite** has no stored functions: capability `StoredFunction` is `None` there, and a `DropFunction` anywhere in any
  pending migration, a `Script` included, is refused with `CapabilityNotSupportedException` before any statement of any
  migration unit runs. A trigger is planned against the live catalogue: only a trigger of that name that sits on the
  stated table is dropped, because SQLite trigger names are database-wide and a plain `DROP TRIGGER name` would drop
  another table's. It has therefore no static text: rendering it for SQLite with `DdlCompiler.Compile` or
  `MigrationBuilder.Render` throws `NotSupportedException`; run it through `MigrationRunner`. What the drop sees is the
  `main` schema only, by the exact name as SQLite compares names (ASCII letters folded, no other letter): the catalogue
  read and the `DROP TRIGGER` statement both name the `main` schema, so a trigger of the `temp` schema or of an attached
  database is out of scope and is never dropped in its place, and two triggers whose names differ only by the case of a
  non-ASCII letter (`tr_é` and `tr_É`) are two triggers, of which only the one named is dropped (ORML-406). A `Script`
  plans every statement before it runs any, so a `DropTrigger` placed after the statement that creates its trigger in the
  same `Script` finds nothing: with `ifExists` (the default) it plans nothing and the trigger stays, without it the unit
  fails with `has no trigger named` and nothing is changed. This is a documented limit, shared by every other operation
  that is planned from the catalogue inside a `Script` (`AddColumn`, `DropColumn`, `DropIndex`): planning a `Script`
  child by child would need the runner to run a child before the next is planned, which the planner contract does not
  do. Put the drop in a later operation of the unit instead (the operations of one unit are planned and run in order).
  SQLite now refuses the pairs that would be silently wrong, instead of documenting them (`AddColumn` after `AddColumn`,
  a soft column added and removed in one `Script`, and the rest of the ordered rule
  in "Rename a table"); what stays the limit is an object that a `RawSql` or `SqliteNode`
  member creates.
- **No trigger or function name is refused as the library's own.** The library installs no trigger and no function, so
  `DropTrigger` and `DropFunction` take any name. The
  library does refuse a change to the tables it keeps for itself (`schema_migrations` and, on SQLite, `orm_object_markers`):
  a constraint operation or a set-based data write on one raises `LibraryOwnedObjectException` (`Provider`, `Kind`, `Name`)
  before any statement of the migration runs, a `Script` included. The refusal is made where every
  migration is validated or rendered (`DdlCompiler`), and `DdlCompiler.Compile` refuses an owned name too. The rule
  is the union of two rules, and both are read: the rule registered under the id the provider reports, asked first, and the
  rule of the serializer the provider forwards. A provider that reports the id of a shipped provider, or forwards a shipped
  serializer, is held to that provider's names. A wrapper that forwards `CreateSerializer()` and reports an id the library does
  not know (`postgres-wrapped`, `Postgres`, `postgres `) is held to the names of the serializer it forwards, whether or not it
  forwards its planner (`LibraryOwnedObjectException.Provider` is the id it reports: a planner a provider hands out validates
  for the provider it was made for, so the runner holds the operations to the names of the provider it was handed first, before
  that planner sees them). A wrapper that reports the id of one
  shipped provider and forwards the serializer of the OTHER (`sqlite` over the PostgreSQL provider, `postgres` over the SQLite
  provider) is held to the names of both dialects. The serializer is made lazily, at most once per operation validated or
  compiled, and only for the first node the id rule leaves unnamed (a node the id rule names is refused without making one); a
  provider whose `CreateSerializer()` throws is stopped at validation with that exception. A wrapper that forwards no planner
  also loses the PostgreSQL planner's run lock (the run is lock-free); forward
  `Planner` to keep the lock. The limit: a provider whose serializer is not one of the library's (a decorator over the shipped
  serializer, a serializer of its own, or none) is not asked for names, because the rule cannot know the names such a serializer
  writes. `DdlCompiler.Validate` and `DdlCompiler.Compile` hold it by the id rule alone: it is refused the names of a shipped id
  it reports and is not refused otherwise; a null serializer does not throw. `MigrationRunner` (`ApplyAsync`, `RevertAsync` and a
  run) holds it the same way when the provider hands out no planner (the statement planner the runner builds then validates with
  `DdlCompiler.Validate`). A planner a provider forwards validates for the provider it was made for, so a decorator that
  forwards the planner of a shipped provider is also refused that provider's own names, under any id it reports. The `Provider`
  of the refusal is the planner's provider id for a name only the planner's provider knows; for a name that the id the wrapper
  reports also names, the runner's own hold fires first and the id is the wrapper's. The runner is stricter than validation here,
  which is the safe
  direction, and the library does not restrict such a provider further; do not rely on a decorator that forwards a planner
  reaching a library name.
- **Lossy.** Both operations are classified `Lossy` with no inverse: a migration holding one has no derived `Down`,
  and `ORMLITE017` names them on a `Reversible` declaration. `ORMLITE016` is reported for a `DropFunction` call when a
  referenced provider package says `StoredFunction=None`; `DropTrigger` needs no capability.
- **The node form is reported too (ORML-408).** A `DropFunction` call and a method group of `DropFunction` were `ORMLITE016`
  already; what is new is `b.Add(new DropFunction("f"))`, a node created as the argument of `MigrationBuilder.Add`, which is
  reported as the call is, as are the other node types that need a capability whatever their arguments are (the list is in
  [Generator diagnostics](generator-diagnostics.md)). The build does not see a need that only an argument adds, a node held in
  a local, a field or the result of a method, a conditional, `switch`, `??` or `with` expression as the argument, a node behind
  a cast to a type that is not its own or a base type, a node nested in another node (a `Script`), a node created outside
  `Add`, a method group of `Add`, reflection or `dynamic` dispatch; the run-time refusal remains for each of them.
- Drop and reference names are held to the identifier limit like declared names: a `DropTrigger`, `DropFunction`,
  `DropTable`, `DropIndex`, `DropView` or `RenameColumn` whose name is over 63 bytes on PostgreSQL is refused with
  `IdentifierTooLongException`, since the server would cut it and drop or change the object that has its first 63 bytes.

The runnable case is chapter 17o of the [demo](../demo/README.md#how-to-read-the-demo).

## Changing the library's own tables

The library keeps tables of its own: the migration history `schema_migrations` and, on SQLite, the object markers
`orm_object_markers`. Which model the migration history follows is the migration author's
decision, and the library has no setting for it: no option names another history table, other columns or another
history model, so none is described here. This section states what the library lets a migration do to these tables and
what was measured to follow. Everything it does not list was not measured; do not assume it.

A third table, `orm_shard_stamp` (SQLite sharding: the one-row stamp each shard file owns, see
[Sharding](sharding.md)), is also the library's own, but the owned-name rule does not name it: no operation on it is refused,
the constraint operations included, and what follows from changing it is not stated here.

**Allowed.**

- `DropTable`, `RenameTable`, `DropColumn` and `AlterColumn` of `schema_migrations` and (SQLite)
  `orm_object_markers` are accepted on PostgreSQL and on SQLite, and on a wrapper provider whichever id it reports and
  whichever shipped serializer it forwards. They are checked like the same operation on any table: SQLite refuses to
  drop the primary key column `version` of `schema_migrations` implicitly (`NotSupportedException`, nothing changes),
  and PostgreSQL does not.
- Still refused with `LibraryOwnedObjectException`, for the same tables: the operations that remove a constraint
  (`DropConstraint`, `DropForeignKey`), the add of a named table-level constraint, a column that carries a check and the
  set-based data writes (see the passages that link here); `AddForeignKey` is not refused for these tables either. A raw
  statement is not checked, and neither is the public node `SqliteDropObject`, which names the object it drops in its
  own member.
- A `RunAsync` that raises this refusal may already have created `schema_migrations` and read it, since it does both
  before it validates the pending migrations; no statement of a migration has run.

**What breaks.** Measured through `MigrationRunner` on a real SQLite file and a real PostgreSQL 19; the engines differ
where they are stated apart.

- `schema_migrations` dropped, or renamed (both engines): the next `RunAsync` creates an empty history table and treats
  every migration as pending, so a migration that was applied is applied again (a counter row that the first migration
  inserted was inserted twice), and both versions are recorded in the new table. After a rename the old versions stay in
  the renamed table, which the library does not read.
- The `version` column of `schema_migrations` dropped: PostgreSQL accepts it and every later run fails with `42703`
  (column "version" does not exist) before anything is applied. SQLite refuses the drop, as above.
- `AlterColumn` on a column the library does not key on (the nullability of `applied_at` of `schema_migrations` was
  measured): nothing the engine notices; the next run goes on.
- `orm_object_markers` (SQLite) dropped, or renamed: the earlier markers are no longer in the table the library reads;
  the next migration that writes a marker creates a new table that holds only its own. After a rename the earlier
  markers stay in the renamed table.
- The schema diff, the baseline run and `RevertAsync` after the model of `schema_migrations` changes (measured on SQLite
  only). Dropped or renamed: the schema diff (`DevelopmentSchemaSync`) reports `ManualRequired` for a changed model and
  applies nothing (an unchanged model is `NoOp`); a baseline run (`MigrateAsync` of the model's contributions) goes on,
  leaves rows and tables as they are and records the baseline versions in the new table, but not a migration it was not
  given; `RevertAsync` of a migration that was applied fails on the missing table (SQLite: `no such table:
  schema_migrations`) and reverts nothing, and once a run has created the table again it refuses the migration as not
  applied (`InvalidOperationException`), still reverting nothing. After an `AlterColumn` of it: the schema diff reports
  the table as unknown metadata, `ManualRequired` even for an unchanged model, while the baseline run and `RevertAsync`
  work as before.
- Not measured, and therefore not stated: those three paths on PostgreSQL.

**What is lost.** The record of which migrations were applied. No derived inverse
restores it: `MigrationOps.Audit` reports `DeclaredReversibleButNotInvertible` for a `Reversible` migration that
holds `DropTable`, `DropColumn` or `AlterColumn` of these tables, and the inverse of a `RenameTable` renames the table
back, moves no row and restores nothing that was lost. Take a backup with the engine's own tools before such a migration.

**Who is responsible.** The migration author, not the library. The library does not guard these tables against these
operations, does not check them afterwards and does not repair them. A wrapper provider that reports a shipped id or forwards
a shipped serializer is held to the same names. One whose
serializer is a decorator over the shipped one, or its own, is held to the names of the id it reports through validation and,
when it forwards a planner, also to the names that planner's own provider refuses through the runner; under an id the library
does not know and with no planner it is not held at all (see the limit under [Drop a trigger or a function](#drop-a-trigger-or-a-function)).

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
refused before any I/O (`PreviewAsync` stays allowed there).

*What the baseline route does.* It runs the model's own migrations, limited to its **managed** tables: a table the model only
maps (an unmanaged entity, whatever it declares, soft deletion included) gets no table from it. It creates each table **strictly** (no `IF NOT EXISTS`), so a table that appears between the observation and the
apply is refused by the database: the unit rolls back, no receipt is recorded and the other table is left as it was. A retry
after an apply that was interrupted between the baseline and its index or reconciliation receipt does not report `NoOp` over
that history: when the baseline is recorded and a generated version of the managed scope is not, `ApplyAsync` records the
missing ones (they run no schema statement) and returns the same `NoOp` report; a database that matches the model without a
recorded baseline stays `NoOp` and writes nothing.

*What is compared.* A table's foreign keys are compared with the model's declarations (name, column, target table and column,
delete action; the update action must be `NO ACTION`, and the key must be a plain one: `MATCH SIMPLE`, not deferrable,
validated). A declared key the existing table lacks, a key the table holds that the model does not declare, and a key held
differently (another action, target or name, or a deferrable, `MATCH FULL` or `NOT VALID` one) are each `ManualRequired` (apply throws,
nothing is applied); equal keys are `NoOp`. A provider that does not report the keys makes the report `Incomplete`, never a
table without keys (the reasons a key fact is Unknown or Unsupported are in the public observation facts, `SchemaFact.Reason`; the report names only the category `foreign-keys`). The diff only observes keys: it never creates, changes or drops one, so a key a model adds is created by
a reviewed migration. A model that adds a new column to a table that declares a foreign key is `ManualRequired`, because the
column may carry the key; a model that adds a new table that declares a foreign key is `ManualRequired` as well. Unique
constraints, other CHECK constraints and declared indexes are not compared with the database (the key, NOT NULL and the
identity CHECK are). A model whose entity declares a **one-to-one** is `ManualRequired` whether its table is missing, changed
or already matches: the unique index of the relation cannot be observed, so the sync does not claim to have verified it (as
for a declared index, soft deletion or many-to-many); the relation is created and changed by a reviewed migration. A type,
nullability or default difference on an existing column is `ManualRequired` and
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

A comment on a table or a column is one operation of its own, `SetTableComment` or `SetColumnComment`, with an inverse when
you supply the prior text ([Table and column comments](#table-and-column-comments)).

`UpdateData` and `DeleteDataWhere(table, where)` are lossy: they overwrite or remove rows, so no `Down` is derived for a migration
that holds one ([Change or remove rows by condition](#change-or-remove-rows-by-condition)).

### What a derived Down removes

A derived `Down` is the inverse of what an operation was written to do, not a record of what it did. Most creates are
guarded: `CreateTable` and `CreateIndex` always render `IF NOT EXISTS` (neither has a flag to turn it off), and
`MigrationBuilder.AddColumn` always passes `IfNotExists = true`. When the object is already there, the `Up` is a no-op and
the derived `Down` still drops it on revert: a table with its rows, a column with its values, an index. These creates
stay `Reversible` and keep their derived inverse (`DropTable`, `DropColumn`, `DropIndex`), because they carry no way to
choose the strict form: classing them `Unknown`, as a guarded `AddForeignKeyWithActions` or `AddCompositeForeignKey` is, would take the derived `Down` from
nearly every migration. The hazard is the price, and it is yours to manage:

- A migration that adopts an object it did not create (a table from an older schema, a column added by hand, an index that
  exists in production) writes its own `Down` that leaves the object, or is declared `Irreversible`.
- `CreateTable` and `CreateIndex` have no strict builder form. `AddColumn` has one only as a hand-built node,
  `b.Add(new AddColumn(table, column, false))`, which fails when the column exists, so its derived `Down` drops a column
  that the migration did create.
- On PostgreSQL a name held by an object of another kind satisfies the create: `CREATE TABLE IF NOT EXISTS` over a view of
  that name is skipped, not refused, and what the derived `Down` then does with that name is the engine's. This residual is
  not handled by the library.
- `CreateSequence` is the one create that does not have the hazard: its derived `Down` drops only a sequence
  that its own migration created ([Sequences](#sequences)).

`MigrationOps.Audit` and the build-time scan (`ORMLITE017`) classify these three creates as reversible, so a migration of
them declared `Irreversible` is reported as needlessly so; the declaration is where you say that a revert would be unsafe.

### Partial indexes

`CreateIndex` and `CreateUniqueIndex` take the key as an array, `string[]` columns or `IndexTerm[]` terms (at least one: an
empty array is an `ArgumentException`), followed by one or more `IndexCondition` values. Only the rows that match every condition are indexed; the conditions are
AND-combined and written as the index's `WHERE` on both providers:

```csharp
b.CreateUniqueIndex("uq_members_email_live", "members", new[] { "email" }, IndexCondition.Null("deleted_at"))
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

A collection-expression key next to a filter (`["email"]`) is the same ambiguity at C# 12, because the collection fits
both `string[]` and `IndexTerm[]`; the example above spells the key `new[] { "email" }` or `new string[] { "email" }`,
which binds at every language version, and a project that pins `LangVersion` to 12 or lower does the same. The collection
expression with no filter was already CS0121 at C# 12 before the filtered overloads existed. A collection expression of
index terms (`[IndexTerm.Asc("email")]`) binds at every language version, because an `IndexTerm` is not a `string`.
Unit tests pin each of these sentences on the oldest supported compiler (Roslyn 4.8.0 at C# 12), and a harness on
Roslyn 4.14 pins the two-null binding and the binding of every spelling of a key next to a filter at C# 13, and the same
two-null ambiguity at C# 12.

The derived inverse of a partial `CreateIndex` is `DropIndex` of the same name, so a migration made of reversible
operations keeps its derived `Down`. A provider whose `PartialIndex` capability is `None` refuses the operation by name
(`CapabilityNotSupportedException`) before any statement of the migration runs, and the build refuses the call
(`ORMLITE016`) when `OrmLiteProviders` names such a provider; the overloads without a filter need no capability.
PostgreSQL and SQLite both hold it `Native`. These overloads take `IndexCondition` values, each one column against one
value; a filter that needs more (a function of a column, `OR`, `NOT`, a list of values) is written with
[`ColumnPredicate`](#name-based-predicates-and-values).

**A flag in a filter on SQLite (ORML-353).** SQLite reads the bare words `true` and `false` as a column or another object of
that name when the table has one, so `WHERE active = true` on a table with a column called `true` would compare two columns
and a unique partial index would accept the duplicates it must refuse. The SQLite provider therefore writes a flag as `1` or
`0` in every expression, an index filter included (`WHERE "active" = 1`); only the expression of a column `DEFAULT`, which
cannot see a column, keeps `true` and `false`, as the schema reader and the orphan check expect that text there. PostgreSQL
writes `true` and `false` everywhere, as before. A SQLite index created by an earlier version with `= true` in its filter is
replaced once by the next index reconciliation, which compares its stored text with the new one (below). Until the
reconciliation has replaced it, the orphan check of a replacement accepts both spellings of a flag in the stored index text.

**What the SQLite reconciliation compares (ORML-353, ORML-409).** The reconciliation decides whether the stored index is the
declared one by reading both texts as SQLite tokens: white space and comments between tokens mean nothing (an index written
by another tool or an older version is not rebuilt for its spacing), the words `IF NOT EXISTS` directly after `INDEX` are
ignored (SQLite does not keep them in the stored text), and everything else is compared exactly, the contents of a quoted
literal or name included. A filter literal that changes by a space, a newline, a letter or the words `IF NOT EXISTS` is a
different filter: the index is dropped and created again with the new one, where an earlier version kept the old index. A
uniqueness change, another term or another table are differences too. The comparison is case-sensitive, as it was.

**What the PostgreSQL reconciliation compares (ORML-409).** The reconciliation builds the declared index on a temporary
probe table and compares the definition PostgreSQL prints for the probe index with the one it prints for the stored index.
Both definitions start with the same words, `CREATE [UNIQUE ]INDEX <name> ON[ ONLY] <schema>.<table> USING `, which differ
only in the table. The reconciliation builds that prefix from the catalog (the declared uniqueness, the index name and the
schema and table of each index, every identifier quoted by `quote_ident`, so as the session quotes it, and `ON ONLY` for the
index of a partitioned table, as `pg_get_indexdef` writes it), removes it by its length, once, from the start of each
definition, and compares what is left exactly. It searches no text, so a key, a filter literal, an index name or a table
name that holds ` ON <table> USING ` or a space is never taken for the prefix, and an unchanged index is kept (the same
`oid`), also in a session with `quote_all_identifiers` on and on a partitioned table; an earlier version dropped and
created again, on every run, an index whose key or filter literal held that text. A definition that does not start with
the prefix (a changed uniqueness, say) is compared whole, so it differs and the index is replaced. The comparison is
case-sensitive. Three limits: an index declared with the name `orm_ix_check`, which the probe table is called, is never
replaced when its declaration changes (the probe index takes the name, as before); a missing prefix or definition makes the
comparison unknown, which keeps the index; and the CI runs this comparison on PostgreSQL 19 only (18 was checked once
by hand, 16 and 17 not; the PostgreSQL 18 server of CI runs the on/off case of the literals and nothing else),
where a server that prints the prefix differently only rebuilds the index on every run and never keeps a wrong one.

**The identity of a filter.** The identity of an index, which names the reconciliation version (see [How reconciliation
versions are assigned](#how-reconciliation-versions-are-assigned)), writes each condition as its column and operator and then,
for a text, its length and its text, for a number `i:` and the number and for a flag `b:` and `true` or `false`; the characters
that carry the structure (backslash, colon, comma, bar) are escaped in every free-text part. No two different filters share
an identity: a text that spells `and status Equal b` is not two conditions, the flag `true` is not the text `True` and the
number `1` is not the text `1`. A value of another kind (an `int`, a `char` or a `double`, which the index refuses when it is
rendered) has an identity of its own that does not tell those kinds apart.

The identity of a term follows the same rule: no two different terms share an identity. A term with an empty collation, which no
engine accepts but which is a different term from one without a collation, writes the collation as a backslash and a zero (a
text the escape never produces), so it has an identity of its own; every other term keeps the identity it had.

### Name-based predicates and values

A migration addresses tables and columns by name, so a condition in one cannot be a `Query<T>` expression. Two small
builders in the `Neemle.OrmLite` namespace write one by name: `ColumnValue` is a value term (a column, a typed literal or
a function of terms) and `ColumnPredicate` is a condition over such terms. Both are immutable, equal when they stand for
the same tree, and made only by their factories; no member takes statement text, a node or a function name, so the text of
the statement is always built by the provider from typed parts.

```csharp
var live = ColumnPredicate.And(
    ColumnPredicate.Equal(ColumnValue.Column("status"), ColumnValue.Text("open")),
    ColumnPredicate.Greater(ColumnValue.Length(ColumnValue.Column("title")), ColumnValue.Integer(0)),
    !ColumnPredicate.IsNull(ColumnValue.JsonKeyValue("doc", new JsonKey("owner"))));

b.Add(new CreateIndex("ix_notes_live", "notes", NodeList.Of([new ColumnRef("rank")]), false,
    new Where(NodeList.Of([live.ToNode()]))));
```

| Value term | Writes |
| --- | --- |
| `ColumnValue.Column(name)` | the column, as one quoted name |
| `ColumnValue.Column(source, name)` | the column of a table of a select source, qualified by the alias that source gave it (`alias."name"`); see [insert rows from a select](#insert-rows-from-a-select) |
| `Text(value)`, `Integer(value)`, `Decimal(value)`, `Bool(value)` | a typed literal (text is quoted, a quote inside it doubled) |
| `Uuid(value)`, `Timestamp(DateTime)`, `Timestamp(DateTimeOffset)` | the canonical text of the uuid, or the library's moment text in UTC (a `DateTime` of kind `Unspecified` is kept as written, `Local` goes through UTC) |
| `NullLiteral()` | the null literal; use it inside a function, not in a comparison |
| `Now()` | the provider's current moment |
| `Lower(term)`, `Length(term)`, `Coalesce(terms)` | the function of the same name; `Coalesce` takes at least two terms |
| `NewUuid()` | a new random uuid for every row of the statement, as canonical lower-case text (needs `GeneratedUuid`) |
| `JsonKeyValue(column, key, order = JsonValueOrder.Text)` | one member of a document column, read in the order its value is compared in, as `IndexTerm.JsonKeyOf` does; the key is written as a literal |

| Predicate | Meaning |
| --- | --- |
| `Equal`, `NotEqual`, `Less`, `LessOrEqual`, `Greater`, `GreaterOrEqual` (left, right) | a comparison of two terms: column against literal, column against column, or any two terms |
| `IsNull(term)`, `IsNotNull(term)` | a test for a missing value |
| `In(term, items)` | the term equals one of the items; neither the term nor an item is the null literal, and at least one item is given |
| `And(operands)`, `Or(operands)`, `Not(operand)`, and the operators `&`, `\|` and `!` | the combination; several operands fold from the left, and every nested operand is written in parentheses, so the text means the tree you built |
| `Always()` | a condition that is always true, for an operation meant to cover every row |

Every refusal is raised at the call, by the name of the argument and, inside a list, its position (`items[1]`,
`operands[0]`), before any node exists: a null argument (`ArgumentNullException`), a column name that is empty, blank, or
holds a NUL character or half of a surrogate pair, a text with the same defect, a `JsonKey` that was never constructed
(`default`) or an undefined `JsonValueOrder`, an `In` with no item, a `Coalesce` with fewer than two terms, an `And` or
`Or` with no operand, and the null literal as a side of a comparison or an item of `In` (it is never equal to anything:
the message says to use `IsNull` or `IsNotNull`; the term that `In` tests may not be it either). A value of a kind the builder has no member for (`float`, `double`,
`DateOnly`) is not accepted at all.

An `IndexCondition` converts to the same predicate (`condition.ToPredicate()`, or implicitly where a `ColumnPredicate` is
taken; the implicit conversion is not total, it throws what `ToPredicate()` throws for a condition it refuses), and the predicate's node is the condition's node for all eight operators and the three value kinds, so an
operation that takes a predicate takes a condition. The conversion also refuses what `ToNode` writes silently: a column
that is empty or defective, an operator that is not one of the eight, a value that is not text, a number or a flag.
`ToNode()` of a condition is unchanged, so an index keeps its identity. The `CreateIndex` and `CreateUniqueIndex`
overloads still take `IndexCondition` values; a predicate reaches an index through the node-level `Add(Node)` (above), and
the same predicate is the filter of a `Delete` or a `Select` run with `ExecuteAsync`, `ScalarAsync` and `RowsAsync`
([typed statements](queries.md)).

What the providers do with a term, as recorded by the Integration tier:

- A decimal literal is an unquoted number on PostgreSQL and its exact quoted text on SQLite. SQLite orders any number before
  any text, so a comparison that carries a decimal literal (or a function with one among its arguments, such as
  `Coalesce(price, Decimal(0m))`) and every `In` over one is written there over the text of both sides under the decimal
  collation, which orders texts as the numbers they spell, exactly: a number of any length (beyond the 28 digits of a
  decimal) and one written with an exponent (SQLite writes the text of a very small or very large `REAL` that way, `1.0e-05`)
  are ordered by value up to an exponent of 10^17 (the comparison looks at the sign, at where the first significant
  digit stands and at the digits, and expands no power of ten). An exponent above 10^17 counts as 10^17 and one below
  -10^17 as -10^17, so two texts that differ only past that bound compare equal or by their digits; the order of number
  texts stays a total preorder. The JSON reader never hands the collation such an exponent (it refuses one above
  1073741823 or below -16383, and a number that is not zero with a large exponent is refused far earlier by the
  131072-digit limit), and the CHECK of a decimal column refuses any exponent text. Only a text that is no number at all
  is ordered as text (a text column). That fallback is not transitive when texts that are no numbers meet numbers (`9` <
  `10` < `5x` < `9`: the numbers by value, `5x` by its characters), so ordering a column that mixes them is undefined. A
  string member of a JSON document is read as PostgreSQL reads it into `numeric`, and that is what is ordered. Leading
  zeros of the digits before the point are not counted; zeros after the point are, they count toward the 16383 limit. A
  member PostgreSQL cannot read as a number reads as a missing value on SQLite too, namely one of more than 131072
  digits before the point, of more than 16383 digits after it (an exponent moves the point first, so `1e-16384` is out
  and `1000e-3` is in), or with an exponent beyond 1073741823. The `0x`, `0o` and `0b` spellings are held to the same
  131072 digits. So both providers pick the same rows, `NaN` and the infinities apart (below). The comparison is exact
  over the texts; a `REAL` operand is compared by the text SQLite gives it, which keeps 15 significant digits. The scope
  is the one of numbers: where the other
  operand is a number (a decimal column, an integer, a function over numbers, a JSON number read), both providers return
  the same rows, `Length(name) > 9.5` and a decimal column against an
  integer included. A JSON member read in `Number` order that sits under a decimal literal is the
  exact text of the number (a member that is no number is a missing value, as on PostgreSQL; a string member that
  PostgreSQL reads as a number, such as `" 12 "`, `"0x10"` or `"1_000"`, is read as that number), so `9007199254740993`
  equals the decimal `9007199254740993` on both. "Under" is structural: below a comparison, a list or a function that
  carries a decimal literal, every such read at any depth is exact, `Coalesce(JsonKeyValue(...), Decimal(0m))` and a read
  two functions deep included. `NaN` and the infinities have no exact text and read as missing there. `IsNull(member)`
  over a member that reads as `NaN` is true on SQLite, where that read is `NULL`, and false on PostgreSQL, where `NaN`
  is a number. A read that has no decimal literal above it (compared with an integer literal or a bound value) is, on
  SQLite, the double read of the query
  path, which keeps 53 bits: whole numbers beyond 2^53 and numbers of more than 17 significant digits are
  not told apart there. An operand that is not a number at all (a text column against a decimal literal) is outside the
  scope: PostgreSQL refuses it (text against numeric has no operator), SQLite decides by the collation's ordinal fallback,
  and the library does not check the type of a column. The cast that the SQLite form needs hides the column from an index:
  a range or an equality over an indexed decimal column is a scan there, not a search. A decimal keeps its scale in the
  text (`1.50`), while two literals that differ only in scale are equal as nodes.
- `Lower` folds ASCII letters only on SQLite (the bundled engine has no ICU); PostgreSQL folds by the database's locale.
  `Length` counts characters on both.
- A type mismatch (text against a number column) is the engine's: the library does not check a literal against a column,
  and the engine's error stands.
- `Now()` is refused by both engines inside an index predicate: SQLite says the use of `strftime()` in an index is
  non-deterministic, PostgreSQL says a function in an index predicate must be marked `IMMUTABLE`. It is accepted in a
  `SELECT`, a `DELETE` and an `UPDATE`.
- A JSON member read in `Number` or `Boolean` order is refused by PostgreSQL inside an index predicate (its input check is
  stable, not immutable) and accepted by SQLite. The `Text` order, `Lower`, `Length`, comparisons with literals and
  decimals are accepted by both.
- A decimal that a migration writes as seed data (`InsertData`) is a different node and is not a `DecimalLit`; a typed
  statement refuses it by name, as it refuses any text written as it stands.
- A very long `And` or `Or` chain is a deep tree. A migration's statement is held to the
  [size limits of a statement tree](queries.md#run-a-typed-statement) when it is compiled (1000 levels, 1 000 000 nodes),
  so a chain of about a thousand terms is refused with an `ArgumentException` (`ParamName` is `tree`); `In` is flat for a
  long list of values. An `InsertData` seed is one statement, and every row and value of it counts. The migration's own
  checks read the tree before that compile and recurse over it, so a chain many times longer can still exhaust the stack
  there.

A column that the filter of an index names with more bytes (UTF-8) than the provider keeps of a name is refused by name with
`IdentifierTooLongException` when the migration is validated, as the names a migration declares are: PostgreSQL keeps 63
bytes, so a longer name would address another column that starts with the same bytes, and SQLite states no limit. The
builders are database-neutral and check no length themselves; a typed statement that names such a column is refused the
same way when it is compiled or run (see [Run a typed statement](queries.md#run-a-typed-statement)).

A term a provider cannot render is refused by name with `CapabilityNotSupportedException` (a decimal literal needs
`ExactDecimal`, a JSON member read needs `JsonDocument`), and the build refuses the call with `ORMLITE016` when
`OrmLiteProviders` names such a provider. Both shipped providers hold both capabilities.

### Rename a table

`b.RenameTable("old_name", "new_name")` renames a table on both providers with `ALTER TABLE "old_name" RENAME TO
"new_name"`. The engine keeps what belongs to the table: its rows, its indexes, the foreign keys that point at it and
the ones it holds, and a view over it. It does not rename what the table owns by name: an index and a constraint keep their old names
(the primary key too), and so does the sequence behind a PostgreSQL identity column, so a table later created under
the old name gets a differently numbered one from the engine. A soft-delete table renames; the
markers SQLite keeps for it (the soft-delete marker) move to the new name with it, in the same
unit, so a later removal of that column for the new name removes it and a table later created under the old name keeps
its own `deleted_at`. Every marker the library keeps for the table moves: the marker of each of
its columns (the soft-delete column, and a soft column that a `RenameColumn` renamed away from `deleted_at`). A marker is
found as SQLite compares a name (ASCII letters folded, no other letter, so `é` and `É` are two tables): a marker that its
writer spelled in another case still moves, the newest of two rows that fold to one key moves and the other is removed, and
a stale marker that a `Raw` drop left under the target name is forgotten, not adopted. A key that a table with a dot in
its name could own (table `a` with a column `b.deleted_at` beside a table `a.b`) is never moved or forgotten: the rename
is refused with `NotSupportedException` naming the key, before any statement, with every marker as it was. PostgreSQL keeps
these markers as comments, which ride the rename. There is no
`IF EXISTS` form: a source that does not exist, a target that does, or the same name twice is
the engine's own error, and the unit is rolled back with its version. Both names are held to the identifier limit (kind
`table`), the source as well as the new name (ORML-376): PostgreSQL cuts a name over 63 bytes, so a 64-byte source would
rename the table that has its 63-byte prefix; `DdlCompiler.Validate` and `Compile` refuse it with
`IdentifierTooLongException` before any command. A `Down` that renames from an over-long name now needs the 63-byte name.
The derived `Down` is the reverse rename.

On PostgreSQL the rename is one block that checks before it renames, in this order: (1) it reads the kind of the source,
and a relation that is not a table is refused by a message that names the relation and its kind (a view, a materialized
view, an index, a sequence or a foreign table, also as a partition; `ALTER TABLE ... RENAME` would accept them, so the
typed table operation does not; a composite type and a partitioned index, which the engine itself refuses with `42809`,
are refused by the same library message, so the check no longer relies on the engine for them), while a table, a partitioned table and a partition rename; (2) it
locks that one relation in `ACCESS EXCLUSIVE` mode (`LOCK TABLE ONLY`: the partitions of a partitioned table and the
children of an inheritance parent are not locked, as `ALTER TABLE ... RENAME` does not lock them either), so that
the table cannot change between the check and the rename, and `MigrationBuilder.LockTimeout` bounds the wait for that
lock; (3) it checks that the name still belongs to the relation it read, and refuses if the name
came to belong to another one while it waited; (4) it renames. Every
catalogue name in the block is written `pg_catalog`-qualified, so a relation or function of the same name earlier on
the `search_path` (a temporary table named `pg_class`, say) cannot stand in for the catalogue. A source that does not
exist is not refused by the library: the lock raises the engine's own error (`undefined_table`), as before. The derived
`Down` is the same block. A rename refused after the lock (a name that moved) holds it until the unit
rolls back, which takes milliseconds; the kind refusal comes before the lock and holds none. The block's lock needs
`UPDATE`, `DELETE` or `TRUNCATE` (or `MAINTAIN`) on the table, which a plain `ALTER TABLE ... RENAME` does not: an owner
who revoked its own privileges must grant itself one first. SQLite refuses a relation that is not a table by its own error; the check above is PostgreSQL's.

**On SQLite a rename in a `Script` follows the ordered rule.** A `RenameTable` as a member of a `Script`, nested ones
included, is no longer refused outright: like every other member it is refused when an earlier member writes a family of
state that it reads (see "Script members on SQLite" below), and it writes the same families itself, so a later member
that reads them is refused after it. Add the rename as an operation of its own to the migration when the `Script` has
such a sibling (the operations of one unit are planned and run in order). PostgreSQL has no such rule; it refuses only a
`DropForeignKey` after such a rename onto its table (see "Conditional constraints" below).

**A column rename moves the column's marker.** `RenameColumn` on SQLite re-keys the marker of the column it renames
(`column:<table>.<column>`) in the same unit, after the `ALTER`: a soft-delete column renamed away from `deleted_at`
keeps its marker under the new name, `DropColumn` of the new name removes it, the removal of the soft-delete version
stays the documented no-op (it looks for `deleted_at`), and a column that you later name `deleted_at` survives that
removal. The derived `Down` moves the marker back. A marker under the new name that no column owns is forgotten.

**Script members on SQLite.** A `Script` is planned before it runs, so a member whose plan reads what an earlier member
changes would be planned from a state that no longer exists. SQLite therefore refuses such a `Script` at validation, before
any statement of any pending version, and the unit refuses it again when it plans a `Script` that was not validated. The
rule is ordered and covers the members of nested `Script`s too: an earlier member that writes one of five families of state
(tables and columns, indexes, triggers and views, object markers, rows, sequences) refuses a later member that reads the
same family, and the message names both members, the family and the remedy: each as an operation of its own. A `Script` whose
later members read nothing an earlier member wrote still applies, for example `CreateTable` then `CreateIndex` or `InsertData`,
`AddColumn` then `UpdateData`, `DropIndex` then `CreateIndex`, `DropView` then `CreateView`. `[AddColumn, AddColumn]` on one
table is refused, as is a foreign key after another one, an index with its live-only
conversion, rows updated before a soft column is removed, and a soft column added and removed in one `Script`: each was
silently wrong. No `MigrationBuilder` method emits a `Script`; they come from hand-built nodes and from the PostgreSQL
lowering, which this rule does not touch. Objects made by `RawSql` or a `SqliteNode` member stay the documented limit above.

| Member of a `Script` on SQLite | Refused when | Exception |
| --- | --- | --- |
| `AlterColumn`, a guarded `AddConstraint`, a kind-checked `DropConstraint` | always (a column change cannot follow another member; the two constraint changes are decided against the live catalogue) | `InvalidOperationException` |
| a guarded `AddForeignKey` | always (it is decided against the live catalogue) | `NotSupportedException` that names `MigrationRunner` |
| any other operation | an earlier member writes a family it reads (see above) | `NotSupportedException` naming both members and the family |

### Sequences

`b.CreateSequence("name", start: 10, increment: 5)` creates a sequence and `b.DropSequence("name")` drops it. Both guards
default to true (`ifNotExists`, `ifExists`); pass false to let a repeated create or a missing drop fail. Start and increment
are the only options: there is no minimum, maximum, cycle, cache or owned-by. An increment of zero is refused by the builder
(`ArgumentOutOfRangeException`, parameter `increment`). `CreateSequence` with `ifNotExists` skips a sequence that exists
whatever its start and increment, silently, without reading the options. `DropSequence` has no inverse (its current value is
lost), so a migration that holds one declares its own `Down` or is `Irreversible`.

**PostgreSQL** (`Sequence=Native`) renders `CREATE SEQUENCE IF NOT EXISTS "name" START WITH 10 INCREMENT BY 5` and
`DROP SEQUENCE IF EXISTS "name"`. The engine decides the sign rules and the library does not copy them: with no minimum or
maximum an ascending sequence needs a start of 1 or more and a descending one a start of -1 or less (`START 0` and a
descending start of 1 are refused by the server, and the unit is rolled back). The extreme `long` values are accepted. The
name of a created sequence is checked against the identifier limit (kind `sequence`), and so is the name of a dropped one
(ORML-376): a 64-byte `DropSequence` on PostgreSQL is refused with `IdentifierTooLongException` by `DdlCompiler.Validate` and
`Compile`, because the server would cut it and drop the sequence that has its 63-byte prefix. A `Down` that drops by an
over-long name now needs the 63-byte name.

**SQLite** (`Sequence=Emulated`) has no sequence object, so a sequence is a row of the library's table `orm_sequences`. The
first `CreateSequence` makes the table inside the migration's transaction and it is never dropped. Both operations are planned
against the live catalogue by `MigrationRunner`; `MigrationBuilder.Render` and `DdlCompiler` have no static statement for
them. A create with `ifNotExists: false` over an existing name is refused, and a drop with `ifExists: false` of a missing name
throws `UnknownSequenceException`; in both cases the whole unit rolls back. Names are compared exactly, so `s` and `S` are two
sequences. Start and increment take any `long` values except an increment of zero. No typed migration operation creates,
changes or writes a table named `orm_sequences` (`LibraryOwnedObjectException`), schema diff ignores the table, and a table
of that name with other columns makes `CreateSequence` fail. The derived `Down` of a guarded create removes the row only when
the version of its own migration wrote it (the `created_by` column of the row).

#### Draw the next value

```csharp
long one = await db.NextValueAsync("order_numbers");
IReadOnlyList<long> five = await db.NextValuesAsync("order_numbers", 5);
```

`NextValueAsync` and `NextValuesAsync` are members of `OrmContext` and of `UnitOfWork`. The first value is the start, then
each draw adds the increment, so values grow for a positive increment and fall for a negative one. A batch comes in the order
it was drawn; do not rely on it being contiguous. A count under one is refused (`ArgumentOutOfRangeException`) before any
statement, and a context from `ForReads()` refuses a draw.

- A name that is no sequence throws `UnknownSequenceException`.
- A sequence with no value left in its range throws `SequenceExhaustedException`; it never wraps or cycles. A batch that
  would pass the end is refused: PostgreSQL loses the values it drew before the end, SQLite takes none. On SQLite a batch is
  also refused when the increment times the number of steps it takes does not fit a `long`.
- On PostgreSQL the end of the range is a failed statement, so a unit of work that reached it is aborted: `CommitAsync`
  throws `TransactionAbortedException`, and disposing the unit rolls it back.
- On PostgreSQL a drawn value is never issued again, whether the unit of work that drew it commits or rolls back.
- On SQLite a draw on a unit of work is part of its transaction: a rollback undoes it and the value is issued again. A draw
  on the context commits by itself and is never issued again. No two committed draws get the same value.
- On SQLite, inside a unit of work draw with the unit's members. A draw on the context needs a connection and the write lock
  of its own. With the default of one connection per database it waits in the
  [admission queue](configuration.md#admission-queue) until the open unit ends, past the busy timeout, so a flow that holds
  the unit and awaits such a draw waits until its token is cancelled. With a higher admission limit the draw waits for the
  write lock instead: it is served if the unit ends within the busy timeout and fails with a busy `SqliteException`
  otherwise.

The runnable case is chapter 17l of the demo ([RenameAndSequencesDemo.cs](../demo/RenameAndSequencesDemo.cs)).

**What the derived `Down` of `CreateSequence` drops on PostgreSQL.** A `CreateSequence` with `ifNotExists` (the default) is decided
inside the migration's transaction against the live catalogue, in the schema a create lands in (the first schema of the
`search_path` that exists): if no relation of that name is there, it creates the sequence and records on it a marker, a comment
`ormlite:created:<version of the migration>`; if the relation is a sequence, it does nothing; if it is anything else (a
table, an index, a view), it is refused by a message naming the relation and its kind, the unit rolls back and nothing is
recorded (the plain `IF NOT EXISTS` would have treated that relation as the sequence and `nextval` would then fail). The
derived `Down` is a `DropSequence` with `OnlyIfCreated` set (the one public addition: an `init` property, false for every
drop you write): it drops the sequence only when the marker is the one its own migration wrote, and otherwise leaves the
sequence, with its position, and succeeds. So a revert never drops a sequence that another tool, or another migration that
guards the same name, made. Three consequences to know:

- A sequence created by an earlier version of the library has no marker, so reverting its migration now **leaves** the
  sequence. A migration that should drop it writes `b.DropSequence(name)`, which is unconditional.
- The marker is the library's: a comment you put on a sequence replaces it, and the revert then leaves the sequence (the safe
  direction). Do not comment a sequence a migration created if you want its revert to drop it.
- `ifNotExists: false` fails on any existing relation of the name, so the sequence is the migration's own and its derived
  `Down` is the plain `DROP SEQUENCE IF EXISTS`. A `DropSequence` rendered outside a migration unit (a direct
  `DdlCompiler` render) is the plain drop too: the marker needs the version, which only the unit knows. A custom
  `IMigrationPlanner` that forwards to the library's planner through the public interface does not pass the version, and its
  units write and read the marker without one. `MigrationRunner.ApplyAsync`, which has no migration, does the same, and an owned drop planned by a unit with
  no version drops a sequence that carries that bare marker (the limit of a version-less unit).
  On PostgreSQL `MigrationBuilder.Render` and `StatementPlanner` render the derived inverse as the plain
  `DROP SEQUENCE IF EXISTS`; only the migration unit applies `OnlyIfCreated`.

Two residuals leave a sequence behind or fail the unit, never drop one that is not the migration's: the create decides in
`current_schema()`, while the owned drop resolves the name along the whole `search_path`, so a `Down` that runs under another
`search_path`, or with an unmarked sequence of the same name earlier on the path, leaves the migration's own sequence; and a
same-named relation in `pg_temp` made earlier in the same unit is seen as the name's holder (a temporary sequence takes the
marker, a temporary table fails the unit with the engine's `42809` and rolls it back).

The other guarded creates are not made ownership-safe; see [What a derived Down removes](#what-a-derived-down-removes).

### Index a JSON key, or search inside a document

`IndexTerm.JsonKeyOf(column, key, order)` indexes one member of a JSON document column, so that a query that filters on
that member can use the index. The term is written as the same read the query layer writes for a literal key (the
`Db.MovedFieldEquals`, `MovedFieldIsNull` and `MovedFieldContains` reads), on both providers. The key is always written as a
quoted literal: quotes, backslashes, `$1`, `--`, semicolons, newlines and text beyond the Basic Multilingual Plane are
plain characters, and the empty key is a valid member name. On PostgreSQL a key that holds a backslash is an escape string,
so it is the same key whatever `standard_conforming_strings` is. A null key, a NUL character, half of a surrogate pair, a null
or empty column or an undefined order is refused with an `ArgumentException`. The order is how the member is read:

| Order | Read as | PostgreSQL | SQLite |
| --- | --- | --- | --- |
| `JsonValueOrder.Text` (default) | text | created | created |
| `JsonValueOrder.Number` | a number | refused by name (`TypedJsonKeyIndex`) | created |
| `JsonValueOrder.Boolean` | a flag | refused by name (`TypedJsonKeyIndex`) | created |

PostgreSQL refuses the number and flag reads in an index expression: the validity test the query layer uses
(`pg_input_is_valid`) is not an immutable function, and the server answers an index over it with SQLSTATE `42P17`
(`functions in index expression must be marked IMMUTABLE`). The refusal is the guarantee: a unit that holds one is refused by
name (`CapabilityNotSupportedException`, `TypedJsonKeyIndex`) before any statement runs and nothing is applied. The read keeps
that form because it reads a string member that PostgreSQL parses as a number or a flag (`' 12 '`, `'0x10'`) as that number,
which the SQLite emulation reads the same way; an immutable spelling by JSON kind would read such a member as no number. To
index a typed member on PostgreSQL, index a custom field with [`IndexTerm.CustomFieldOf`](#index-a-custom-field) (number and
boolean kinds, an immutable read by JSON kind), or index the key in the default text order. No shipped query form reads a
number or a flag by a literal key before the custom-field work of ORML-311, so a Number or Boolean JSON-key index is used by
reads built from nodes only. A Number or Boolean term has no text to lower or collate: `Collate` on one throws an
`ArgumentException` at the call (parameter `collation`), and a `Lower` or `Collation` that a `with` expression sets is refused
when the node is built (parameter `Lower` or `Collation`).

```csharp
b.CreateIndex("ix_docs_theme", "docs", IndexTerm.JsonKeyOf("doc", "theme"));
b.CreateIndex("ix_docs_body", "docs", IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment), "doc");
```

Which reads use a JSON-key index: a literal-key equality read (`Db.MovedFieldEquals`) and `Db.MovedFieldIsNull` use it on both providers. On SQLite the library writes the compared value as `+CAST(@p AS text)`: the unary plus removes the text affinity of the cast, which SQLite needs to match a function-result index expression, so a hand-written equality should be written the same way. `Db.MovedFieldContains` is a substring match and uses no b-tree index on either provider. `Db.JsonKeyEquals`
binds its key as a parameter, which SQLite never matches to an expression index, and PostgreSQL matches only when it plans
for the value (a custom plan). `CreateIndex(name, table, IndexMethod, IndexTerm first, params IndexTerm[] rest)` takes the index method. The
default, `IndexMethod.BTree`, is the ordered index and writes the same text as the overload without a method.
`IndexMethod.Inverted(InvertedOperatorClass)` writes a GIN index on PostgreSQL: `JsonPathContainment` is `jsonb_path_ops`
(containment, `@>`, over a `jsonb` column or a `jsonb`-valued expression) and `TrigramText` is `gin_trgm_ops` (text
search; the `pg_trgm` extension must be installed, otherwise the unit fails with the server's own error and rolls back).
The class applies to every term of the index. The JSON path class indexes a JSON value, so a term that reads text (a JSON
member read from `IndexTerm.JsonKeyOf`, `IndexTerm.LowerOf`) is refused by name with an `ArgumentException` naming the
index, where the call is written; use the trigram class for such a term, or index the JSON column itself. The same
refusal covers a hand-built `CreateIndex` node, and so does a node that is both `Unique` and inverted: an inverted index
cannot enforce uniqueness (the builder has no unique form), and neither node reaches the database. A class that does not
fit a plain column's type, an explicit direction and a null placement on an inverted term are left to the engine, which
refuses them in its own words; the library writes them as asked. An inverted index has no filtered form. SQLite has no inverted index: a unit that holds one is refused
by name (`CapabilityNotSupportedException`, `InvertedIndex`) before any statement runs, and the build refuses the call
(`ORMLITE016`) when `OrmLiteProviders` names SQLite. A constant Number or Boolean order is refused the same way for
PostgreSQL.

A Number or Boolean order that is only known at run time is the one the build cannot read. `JsonKeyOf` with an `order` that is not
a constant (a variable, a parameter, a cast) warns with `ORMLITE063` for a project that names PostgreSQL, because the value
may be a Number or a Boolean, which PostgreSQL refuses by name at run time; the same warning covers an `AddColumn` whose `type`
is not a constant (`JsonDocument`, `ExactDecimal`) and an `AddForeignKeyWithActions`, `AddCompositeForeignKey`, `AddUniqueConstraint` or
`AddCheckConstraint` whose `ifNotExists` is not a constant (`CatalogGuard`) for a provider that states `None`. The constant Text order, an omitted
argument and a method group warn about nothing, and a constant Number or Boolean stays the `ORMLITE016` error. Pass a constant, or
guard the call for that provider and suppress `ORMLITE063` around it ([generator diagnostics](generator-diagnostics.md#provider-capabilities)).

The overload carries `[OverloadResolutionPriority(-1)]`, so no call that bound before binds differently from C# 13 on (C# 14
is the default for net10.0). A project that pins `LangVersion` to 12 or lower must not pass the literal `default` as the
third argument followed by an index term (CS0121, never a silent rebind); `default(IndexMethod)` and `IndexMethod.BTree` bind
everywhere.

An index has at least one term. The overload that takes a method asks for the first term, so a call with no term does not
compile (CS1503, or CS7036; never an ambiguity and never another overload): pass at least one term, and `terms[0], terms[1..]`
when the terms are in an array. The other `CreateIndex` and `CreateUniqueIndex` overloads take an array and keep their signature,
so an empty array is refused when the call is made, with an `ArgumentException` that names the index and the argument
(`columns` or `terms`); a node with no term, built by hand, wrapped in a reconcile or declared by a managed entity, is refused
by name before any statement of the unit.

On SQLite the index expression calls the library's connection functions, which are registered on every connection the
library opens. Another tool can open the file, read every table and drop the index, but an insert, an update, a delete
with a `WHERE` clause on the indexed table, `REINDEX` and `PRAGMA integrity_check` fail there with `unknown function` (the
a connection that the library did not open has none of its functions, see [JSON on SQLite](providers.md#json-on-sqlite)). An unfiltered `DELETE FROM` may succeed: SQLite
can empty a table without reading its indexes, which depends on the SQLite version, so it is no part of the contract.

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

**A default built by hand.** An `AlterColumn` node built by hand and added with `Add` carries the same kinds of default,
and `Validate`, `Render` and `Compile` of both providers refuse the others before any statement of the run: a `RawSql`,
a column reference, a `NULL` and every other node are an `InvalidOperationException` that names the kind. A `StringLit`
whose value holds a NUL or a lone surrogate is refused by name `StringLit.Value`, as everywhere (ORML-399). A `BareLit`
is accepted only as a plain finite number: an optional sign, ASCII digits with an optional point and digits (or a point
and digits), an optional exponent, no other character, and a value a `double` holds as a finite number (`7`, `1.5`,
`1.`, `.5`, `-2.5E+3`, `+.5e-3` and `1e-400` pass; `NaN`, `Infinity`, `1e400`, `0x10`, `1;x`, an empty text, white
space, a NUL and a non-ASCII digit are refused). The refusal is an `InvalidOperationException` that names the column and
the table, says the default is not a plain finite number, and repeats nothing of the text. The builder is narrower
still: `SetDefault(Node)` refuses every `BareLit`, and `SetDefault(object)` takes a number whose text is always a plain
finite number (a `NaN` or an infinity is an `ArgumentException` at the call); PostgreSQL writes it as that number, and
SQLite writes a `decimal` as its exact quoted text (`DEFAULT '12.34'`) and any other number as that number. This rule is
for the default of an `AlterColumn` only: a `BareLit` as the default of a hand-built `ColumnDef` (`CreateTable`,
`AddColumn`) is still written as it stands (see [A node built by hand](#change-or-remove-rows-by-condition)).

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
cannot delimit, is refused by name (the column, the table and the reason) without repeating the stored column text, never guessed. A stated current type
that the stored column does not match (a stale `From`) is refused the same way, naming the stated type only, and the decimal rules
of the column match by what they are (quoted or differently cased names, a `CONSTRAINT` prefix, other spacing), not by their text.

**Stored SQL that reads the column (SQLite).** Everything the rebuild puts back is read again by SQLite under the column's
new type, where PostgreSQL refuses a type change under it (a rule `c > 10` would compare text with a number, a partial
unique index `WHERE c > 5` would let a row leave the index and accept a duplicate, a generated column would flip its value).
So when a type change rewrites the stored type (`Int32` to `Text`, `Double` or `Decimal`, a decimal precision or scale; not
`Int32` to `Int64` or `Uuid` to `Text`, which plan nothing and read the same values afterwards), the unit is refused by name
before any change of the unit, when any of these reads the column: a `CHECK` rule of the column itself, of another column or of
the table; a generated column of another column; an index whose `WHERE` predicate or key expression reads it (a plain key on
the column itself is rebuilt with the table and reads nothing); a view or a trigger that names it, or that selects every
column of the table; a foreign key of the column, or of any table, that joins it. A name counts as read when it stands as a
name in the stored text (bare, double-quoted, bracketed, back-quoted, single-quoted, in any case, or qualified), and is not
the name of a function called with parentheses; comments never count. SQLite takes a single-quoted string wherever a name is
expected (`t.'a'`, `USING ('a')`, `FROM 't'`, `new.'a'`, `UPDATE OF 'a'`, an index `WHERE t.'a' > 1`, a table-level
`FOREIGN KEY ('a')`, `REFERENCES t('a')`), so the scan counts a text literal as a possible name: a literal that equals the
column or the table is refused even where it is only a value (`WHERE x = 'a'` over a column `a`), a documented
over-refusal, and a literal that equals neither never refuses. Names are compared as SQLite compares them (ASCII letters
folded, no other letter), so a column `é` and a column `É` are two columns, and a reader of one is not a reader of the other.
A column of another table with the same name in a view or a trigger is refused as well, because the library reads tokens
and does not resolve names (it errs towards refusing). A view or trigger that holds the word `NATURAL` is refused too,
because `NATURAL JOIN` reads every column of the same name without spelling it; that includes a view or trigger over the table that holds a bare column or alias spelled
`natural` (spelled quoted or bracketed, it is not a join word), and a trigger of the table itself that holds the word.
What is guaranteed is that every reader named above is refused and that the scan errs towards refusing; a reader the
stored text does not show (a virtual table that reads the column through its option text) is outside it. Stored SQL the
library cannot read is refused the same way. The message names the column and the reader (the index, the view, the
trigger, the generated column), which are identifiers of your own database, and does not repeat the text of a column definition. The way on is the one PostgreSQL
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
other text kinds, but cannot tell `Int32` from `Int64` or `Uuid` from `Text` (what that lets through is under
[Engine-dependent value semantics](#engine-dependent-value-semantics-of-a-column-change)). A change that states no type reads nothing.
A third-party provider that runs the generic statement planner gets the static check only.

**Rollback.** The operation records nothing about the column's earlier default or nullability, so it is classified
`Unknown` and has no derived inverse: a migration that holds it declares its own `Down` (`AlterColumn` again, or `Raw`),
or is `Irreversible`. The build warns (`ORMLITE017`) when a `Reversible` migration holds it without a `Down`. The
development schema sync is unchanged: a type, nullability or default difference stays `ManualRequired` and the diff never
emits `AlterColumn`; write the reviewed migration instead.

#### Engine-dependent value semantics of a column change

Three outcomes of `AlterColumn` differ by engine. Each is pinned by the Integration tier (`AlterColumnValueSemanticsScenario`,
findings L2, L4 and L9 of ORML-393): L2 and L4 with the value observed on SQLite and on the PostgreSQL server the run names
(`ORMLITE_TEST_POSTGRES`; PostgreSQL 19 in the default `tests/compose.yaml`), L9 on SQLite only, because PostgreSQL has no such
check and no test. Who decides differs: the PostgreSQL refusal in L2 and the failure in L9 are refusals the library makes (its
check of the stated `From`, its whole-database foreign key check); the SQLite rounding in L2 and both L4 outcomes are what the
engine does with the statement the library plans. ORML-393 changed no behavior; a fix, if wanted, is its own item.

- **A stale `From` between integer widths rounds on SQLite (L2).** `ChangeType(Int32, Double)` on a column that is really `Int64`
  and holds `9007199254740993`: SQLite cannot tell `Int32` from `Int64` (see [The stated type is checked](#change-a-column)), so
  the unit applies, the column becomes `real` and the value reads back `9007199254740992`. PostgreSQL refuses the stale `From`
  with the library's own error (`column 'v' of table 'l2' is bigint, not the integer the migration states; nothing was changed.`)
  and leaves the column type and the value as they were. Stating the real type does not help: `Int64` to `Double` is refused by
  the library's own conversion rule on both engines (see the conversion table under
  [Change a column](#change-a-column)), and nothing is changed. An exact result comes from `Decimal`, `Text`, or
  a copy into a new column.
- **A default that does not fit the column type is left to the engine (L4).** The library checks the kind of a default (a typed
  literal, `Defaults.Now`, `Defaults.EmptyDocument`), not the type of the column, which the change may not state, so for the two
  literals pinned the engine decides. `SetDefault(true)` on a text column is accepted by both: SQLite keeps `true` as the default
  in its catalogue and a row inserted without the column reads the text `1`; PostgreSQL keeps `true` as `column_default` and the
  row reads `true`. `SetDefault("abc")` on an `Int32` column: SQLite accepts it, keeps `'abc'` in the catalogue and a row inserted
  without the column reads the text `abc` in the integer column (the row already there is unchanged); PostgreSQL refuses it with
  SQLSTATE `22P02` (the part of its error the test pins), the column keeps no default and the migration is not recorded. Other
  literals and a `ColumnDef` default are not covered by these pins.
- **A change that plans nothing still runs the whole-database foreign key check on SQLite (L9).** `Int32` to `Int64` on a
  non-key integer column plans no statement. A SQLite database that already holds a foreign key violation in an unrelated table
  still fails the unit (`the migration leaves 1 row(s) that violate a foreign key, the first in table 'fk_child' (row 1) against
  'fk_owner'; nothing was changed.`), the migration is not recorded and the three fixture tables are unchanged; a database
  without a violation passes, plans nothing and leaves those tables as they were. The way on is to repair the rows first
  (`PRAGMA foreign_key_check` lists them). The reason is in the code, not in a test: an `AlterColumn` unit on SQLite is one that
  may rebuild a table, whether or not this change does. PostgreSQL has no such check.

### Conditional constraints: add if absent, drop if present

A migration body that has to run twice (once where the constraint is missing and once where it is already there) is
written with the typed members below, and never with a hand-written `DO` block or catalogue probe. The library reads its
own catalogue to decide, so the body is the same on every provider and nothing in it is statement text.

```csharp
b.AddForeignKeyWithActions("fk_item_team", "item", "team_id", "team", "id", ReferentialAction.Cascade, ifNotExists: true);
b.DropForeignKeyGuarded("fk_item_team", "item", ifExists: true);
b.DropConstraint("item", "uq_item_code", ifExists: true);   // a named constraint of any kind
```

- **`AddForeignKeyWithActions(..., ifNotExists: true)`** and **`AddCompositeForeignKey(..., ifNotExists: true)`** add the key
  only when the table holds no constraint of that name, of any kind. `ifNotExists` is the last, optional parameter of those two
  members; the five-string `AddForeignKey` has none. The match is the name alone: a key with the same name and another definition
  is left as it is, and an equal definition under another name adds a second key. A table that does not exist is the
  provider's own error, with the guard on or off. The guarded add has no static statement: `MigrationBuilder.Render`,
  the schema-diff fixture preview and `DdlCompiler.Compile` refuse it by name and say to run it through `MigrationRunner`,
  where the decision is made.
- **`DropForeignKeyGuarded(name, table, ifExists)`** and **`DropConstraint(table, name, ifExists)`**
  drop a constraint; the first drops foreign keys only and takes the name first, the second drops any kind and takes the
  table first. With `ifExists: true` a table that has no constraint of that name is left as it is; with
  `false` the absent constraint is an error and nothing changes: on SQLite the planner raises `InvalidOperationException`
  before any statement (`table 't' has no constraint named 'x'`, or `has no foreign key constraint named` for
  `DropForeignKey` and `DropForeignKeyGuarded`), and on PostgreSQL the server's own error surfaces unchanged. A table that does not
  exist is an error with `ifExists` too. The two-argument `DropForeignKey(name, table)` is the member of version 0.1.0, unchanged and strict, and the only member of
  that name: its method group infers `Func<string, string, MigrationBuilder>` and a lookup by name alone finds one method.
  `DropForeignKey` and `DropForeignKeyGuarded` drop foreign keys only, in every form and on both providers: a constraint of another kind that carries
  the name (a unique, check, primary key or exclusion constraint) is refused by name, with a message that points to
  `DropConstraint`, before any statement (PostgreSQL reads the catalogue first for this, as the guarded add does, because
  its `DROP CONSTRAINT` would otherwise drop whatever carries the name; for a drop inside a hand-built `Script` it reads
  before the first statement of the `Script`, so PostgreSQL also refuses the drop by name, with `NotSupportedException` and
  before any statement, when an earlier member of the same `Script`, nested ones included, is of a kind that may add a
  constraint the read did not see: a `CreateTable`, `AddColumn` or `AddConstraint` on that table, a `RenameTable` to its
  name, or a `RawSql`, a provider node or any other node whose effect the library does not read. The rule goes by the kind
  of the member alone, so a plain `AddColumn` with no constraint is refused too);
  `DropConstraint` is the member for any kind. One limit: the kind check and this refusal look at `Script` members only.
  A `DropForeignKey` placed by hand inside the PostgreSQL nodes `PgBlock` or `PgIf` is not checked, so inside a `PgBlock`
  it drops whatever constraint carries the name. A `PgIf` outside a `PgBlock` is not a statement PostgreSQL accepts.
  The constraint name of every drop form (`DropConstraint` and `DropForeignKeyGuarded` with `ifExists` true or false, and the two-argument `DropForeignKey`) is checked against
  the provider's identifier limit (63 bytes on PostgreSQL) as `AddForeignKey`'s is, so a name the server would cut is a named
  error before any statement: the server would otherwise drop the constraint that carries the cut name, of whatever kind.
- **A name is carried once, or the drop is refused.** SQLite accepts the same constraint name twice (two clauses of one column,
  or a column clause and a table-level definition). A drop by such a name is refused by name and changes nothing; a drop
  that does name one constraint cuts only the clause of that constraint's own kind, so a `NOT NULL`, `DEFAULT` or `COLLATE`
  clause of the column that carries the same name stays. On SQLite a plain `AddForeignKey` is refused as a duplicate when a
  primary key, foreign key, unique or check constraint of the table already carries its name, written inline on a column or
  at the table level, as it always was for a table-level name (the guarded add treats it as present), while a name carried
  only by a `NOT NULL`, `DEFAULT` or `COLLATE` clause is no constraint of those four kinds and a plain add of it is accepted;
  on PostgreSQL the plain add has no check of the library's and the server decides.
- **The library's own tables keep their constraints.** `DropConstraint`, `DropForeignKey` and `DropForeignKeyGuarded` on the migration
  history table (`schema_migrations`) and, on SQLite, the object-marker table
  (`orm_object_markers`) are refused with `LibraryOwnedObjectException` before any statement, by the owned-name rule,
  with its reach (the union of the rule of the id the provider reports and the rule
  of the serializer it forwards; see the limits under [Drop a trigger or a function](#drop-a-trigger-or-a-function)). The refusal covers the constraint
  operations and the set-based data writes; `DropTable`, `DropColumn`, `RenameTable` and `AlterColumn` of a library table
  are not refused (removing the migration history is the author's decision; what follows from it is
  stated under [Changing the library's own tables](#changing-the-librarys-own-tables)).
- **The lookup** is `ISchemaCatalog.ConstraintAsync(table, name)`, which answers a `CatalogConstraint(Name, Kind)` with
  `CatalogConstraintKind.PrimaryKey`, `ForeignKey`, `Unique` or `Check` (PostgreSQL also reports `Exclusion` and
  `ConstraintTrigger` and, from PostgreSQL 18, where a NOT NULL is a constraint row of its own, `NotNull`; so a guarded add
  over a name that any of them holds is a no-op, and `DropForeignKey` refuses it by name, pointing at `AlterColumn` for a
  NOT NULL), or `null` when the table has no such constraint or the table does not exist. It matches the name exactly on PostgreSQL, where the name was
  quoted when it was written, and ASCII case-insensitively on SQLite, as the table rebuild does. A catalogue of your own
  that implements `ISchemaCatalog` gets a default `ConstraintAsync` that refuses by naming its type, never an "absent" that
  would make a guarded add run twice; a catalogue that wraps another one must forward the call.

How each provider decides:

| | PostgreSQL | SQLite |
| --- | --- | --- |
| Guarded add | the migration's unit reads `pg_constraint` for the table and name inside its own transaction, when the operation is planned, so an earlier operation of the same migration is seen; a key already there plans no statement | the stored `CREATE TABLE` text is read; a key already there plans no statement and rebuilds nothing, otherwise the add is the [table rebuild](#provider-behavior-during-schema-changes) of a plain `AddForeignKey` |
| Drop with `ifExists` | `ALTER TABLE ... DROP CONSTRAINT IF EXISTS` | no statement when the table exists and holds no named constraint of that name, otherwise the rebuild; a table-level definition is removed, and an inline `CONSTRAINT n ...` clause is cut out of its column (a column definition the library cannot segment safely is refused by name) |
| Constraints it can see | primary key, foreign key, unique, check, exclusion, constraint trigger, and from PostgreSQL 18 NOT NULL | only constraints **written with a name**: `CONSTRAINT n PRIMARY KEY (...)`, `UNIQUE`, `CHECK`, `FOREIGN KEY` at the table level, and `CONSTRAINT n PRIMARY KEY`, `UNIQUE`, `CHECK`, `REFERENCES` inline on a column. An unnamed one and the primary key the library writes for `CreateTable` have no name there, so they read as absent: `DropConstraint(..., ifExists: true)` on them is a no-op and the strict form is an error |
| Primary key | dropped like any constraint | a named table-level primary key is dropped by the rebuild (the rows are copied and get new rowids, as in every rebuild); a table declared `WITHOUT ROWID` is stored as its primary key, so dropping it is refused by name and nothing changes |

Behaviour to plan for:

- Re-running a migration body twice leaves the schema as the first run left it, on both providers; adding the same key
  twice inside one PostgreSQL migration adds it once, because the second operation is planned after the first ran.
- Dropping a unique or primary-key constraint takes its backing index with it on PostgreSQL, and fails while a foreign
  key of another table depends on it (no `CASCADE` is offered); SQLite refuses the same drop when the unit checks the
  foreign keys before it commits. In both cases the unit changes nothing.
- Check then act: the catalogue is read and the statement runs one after the other inside the unit's transaction, so a
  session that is not a library run (a hand-run `ALTER TABLE`, another application) can add or drop the same constraint
  between the two. The run's advisory lock on PostgreSQL and the single-writer gate on SQLite keep two library runs apart, which
  is all they bound; the transaction does not close the window against a foreign session. A rerun of a settled migration
  takes no lock on the table.
- The catalogue read of the PostgreSQL unit is bounded by the server's `statement_timeout`, which the unit's transaction
  carries; it sets no client-side command timeout, as the library's other catalogue reads.
- The guarded add has **no derived `Down`**: it is classified as unknown, not reversible. Whether it added the key is decided
  when it runs, and a rollback must never drop a key the migration did not create (a derived `DropForeignKey` would drop the
  pre-existing key of a migration whose `Up` was a no-op). A migration that holds one writes its own `Down`, which knows
  whether it owns the key (for example `DropForeignKeyGuarded(name, table, ifExists: true)` where the migration is the only
  creator), or is declared `Irreversible`; a `Reversible` declaration with neither is the existing finding (ORMLITE017 at
  build time, a refused revert at run time that leaves the key where it is). The plain, unguarded add keeps its derived
  inverse. The two drops have no derived inverse either (the definition is not kept).
- The guarded add asks for `AlterConstraint` and `CatalogGuard`, the drops for `AlterConstraint`; a provider that holds
  either as `None` refuses the operation by name before any statement of the run, and `ORMLITE016` reports a call whose
  `ifNotExists` is the constant `true` for a project that names such a provider. No new capability was added.
- All three foreign key members (`AddForeignKey`, `AddForeignKeyWithActions`, `AddCompositeForeignKey`) ask for `AlterConstraint`; both shipped providers hold it.

### Table constraints: UNIQUE and composite keys

A table declares its keys and unique constraints inside `CreateTable`, and an existing table gets a unique constraint with
`AddUniqueConstraint`. Everything is typed: no member takes statement text, and the same call runs on both providers.

```csharp
b.CreateTable("order_line", t => t
    .Column("order_id", ColumnType.Int64, nullable: false)
    .Column("line_no", ColumnType.Int32, nullable: false)
    .Column("sku", ColumnType.Text)
    .Column("tag", ColumnType.Text)
    .PrimaryKey("order_id", "line_no")                  // PRIMARY KEY ("order_id", "line_no"), unnamed
    .Unique("uq_order_line_sku", "order_id", "sku"));   // CONSTRAINT "uq_order_line_sku" UNIQUE ("order_id", "sku")

b.AddUniqueConstraint("customer", "uq_customer_email", "email");                      // one column
b.AddUniqueConstraint("customer", "uq_customer_name", ["last_name", "first_name"]);   // columns in this order
b.AddUniqueConstraint("customer", "uq_customer_ssn", "ssn", ifNotExists: true);       // only when the name is free
```

- **`PrimaryKey(params string[] columns)`** is one table-level key over the columns, in call order: the key position the
  catalogue reports for a column (`CatalogColumn.KeyPosition`) is its place in the list, on both providers. It writes the
  text the library writes for an entity with a composite key, so a table made by the builder and one made from an entity
  are the same table. The key is **unnamed**: PostgreSQL names it `<table>_pkey` (`ISchemaCatalog.ConstraintAsync(table,
  "<table>_pkey")` finds it), SQLite keeps no name, so the lookup answers `null` there and the key cannot be dropped by name;
  the columns carry it (`KeyPosition`) on both. Declare every key column with `nullable: false`: a nullable key column is
  refused by name rather than rewritten, because PostgreSQL makes a key column NOT NULL itself and SQLite does not (a
  non-integer key column accepts NULLs there).
- **`Unique(string name, params string[] columns)`** writes `CONSTRAINT <name> UNIQUE (<columns>)`, columns in call order. A
  row that repeats the whole tuple is refused (`ConstraintViolationException` of kind `Unique`; on PostgreSQL its
  `ConstraintName` is the name); tuples that differ in one column, and tuples that hold a NULL in any column, repeat freely on
  both providers (no `NULLS NOT DISTINCT` is offered). `ISchemaCatalog.ConstraintAsync` reports it as `Unique` on both.
  The catalogue does not list a constraint's columns; the order is read from `pg_constraint.conkey` on PostgreSQL and from the
  stored table text on SQLite.
- **`AddUniqueConstraint(table, name, columns, ifNotExists = false)`** and the single-column member add the constraint to an
  existing table; the table comes first, as it does for `DropConstraint`. PostgreSQL runs one native statement, which builds
  the backing index under the table lock, so a long table wants the migration timeouts; SQLite
  [rebuilds the table](#provider-behavior-during-schema-changes) (rows copied and given new rowids; indexes, triggers, views
  and the foreign keys of other tables are put back, and the foreign-key check runs before the unit commits). Rows that already
  repeat the tuple fail the migration with an error and nothing is changed (the engine's own for the rows and the column; on SQLite the library's own, naming the table, for a name that is already taken and for a table that does not exist), and so do a name that any
  constraint of the table already carries (of any kind), a column the table does not have and a table that does not exist.
- **`ifNotExists: true`** adds nothing when the table already holds a constraint of that name, of any kind; the match is
  the name alone (the definition is never compared). The decision is the catalogue read, inside the PostgreSQL unit and from the
  stored text on SQLite, where a skipped add rebuilds nothing. The guarded add has no static statement: `Render` and
  `DdlCompiler.Compile` refuse it by name, and it cannot be a member of a `Script`.
- **Names.** The constraint names of one table are one namespace, compared without regard to ASCII case in the neutral API
  (so a table valid on SQLite is valid on PostgreSQL): two constraints of one `CREATE TABLE` that carry the same name, a
  unique constraint and a foreign key included, are refused by name when the table is declared, and a hand-built
  `CreateTable` is refused the same way. Column names a constraint lists are matched exactly. A name over the provider's
  identifier limit (63 bytes on PostgreSQL) and a column of a unique constraint over it are refused by name before any
  statement. On PostgreSQL a unique constraint's name is also the name of the index that backs it, in the relation
  namespace of the schema: a name that another table's index or any other relation carries is the server's error, and
  the library does not look for it first.
- **Refusals when the table is declared** (all by table and column or constraint name, whatever the order of the calls):
  a `PrimaryKey` or `Unique` column the table does not declare, a nullable `PrimaryKey` column, `PrimaryKey` together with a
  column declared `primaryKey: true`, `PrimaryKey` called twice, and two columns declared `primaryKey: true` (that last was a
  provider error when the migration ran, and is now refused when the call returns). A null, empty or repeated column list, or a
  blank column, is refused at the call.
- **Owned tables.** A constraint added to `schema_migrations` and, on SQLite, `orm_object_markers` is refused
  with `LibraryOwnedObjectException`, as a drop is.
- **Rollback.** The plain add is reversible: its derived `Down` drops the constraint, and only while the name still carries a
  unique constraint (a name that now carries another kind is refused rather than dropped). The guarded add is classified
  unknown and has no derived `Down`, as the guarded foreign key: the migration writes its own `Down` or is `Irreversible`.
  `CreateTable` with the new clauses stays reversible (its inverse is `DropTable`). `DropConstraint` still drops a constraint
  of any kind, and on PostgreSQL takes a unique constraint's backing index with it.
- **Capabilities.** The add asks for `AlterConstraint` (native on PostgreSQL, emulated by the rebuild on SQLite), and for
  `CatalogGuard` when `ifNotExists` is true; no capability was added. `ORMLITE016` reports a constant `ifNotExists: true`
  for a provider whose manifest says `CatalogGuard=None`, and a guarded add is listed for `ORMLITE017`.
- **Schema diff.** The schema diff does not read unique constraints, so a table with one reads as unchanged on both providers.
  A table with a composite key or a multi-column constraint (made by `PrimaryKey`, by `Unique`, or from an entity with a
  composite key) diffs to `NoOp` against its entity on SQLite and on PostgreSQL (ORML-590; before it, SQLite reported the
  second key part as a `KeyOrConstraintChange` and PostgreSQL ended in `SchemaDiffError.ProviderFailure`).

**Known limits.** Constraint names are compared exactly on PostgreSQL and without regard to ASCII case on SQLite, and the plain add reads nothing
on PostgreSQL, so `PK_T` beside an existing `pk_t` is added there and refused on SQLite: use one spelling of a name on both providers. A kind-checked
`DropConstraint` (the one `DropCheckConstraint` builds) has a text for `Render` and the static compile but is decided against the catalogue when
it runs. A guarded foreign key add is refused inside a `Script` on both providers, as the other guarded adds are, but with
`NotSupportedException` where they raise `InvalidOperationException`, and a foreign key add is not refused for a table the
library keeps for itself (ORML-277). A `UNIQUE` or `PRIMARY KEY` that names `a` and `A` is refused
by the SQLite planner as one column named twice.

### CHECK constraints

A table declares named CHECK constraints inside `CreateTable`, at the table level and on a column, and an existing table gets
one with `AddCheckConstraint` and loses one with `DropCheckConstraint`. The condition is the typed
[`ColumnPredicate`](#name-based-predicates-and-values) (an `IndexCondition` converts to one): no member takes statement text, and
the same call runs on both providers.

```csharp
b.CreateTable("product", t => t
    .Column("id", ColumnType.Int64, nullable: false, primaryKey: true)
    .DecimalColumn("price", 12, 2)
    .Column("stock", ColumnType.Int32)
    .Column("code", ColumnType.Text)
    .ColumnCheck("price", "ck_product_price", ColumnPredicate.GreaterOrEqual(ColumnValue.Column("price"), ColumnValue.Decimal(0m)))
    .Check("ck_product_stock", ColumnPredicate.GreaterOrEqual(ColumnValue.Coalesce(ColumnValue.Column("stock"), ColumnValue.Integer(0)), ColumnValue.Integer(0)))
    .Check("ck_product_code", ColumnPredicate.GreaterOrEqual(ColumnValue.Length(ColumnValue.Column("code")), ColumnValue.Integer(3))));

b.AddCheckConstraint("product", "ck_product_code_set", ColumnPredicate.IsNotNull(ColumnValue.Column("code")));
b.AddCheckConstraint("product", "ck_product_cap", ColumnPredicate.Less(ColumnValue.Column("stock"), ColumnValue.Integer(10000)), ifNotExists: true);
b.DropCheckConstraint("product", "ck_old_rule", ifExists: true);
```

- **`Check(name, predicate)`** writes `CONSTRAINT <name> CHECK (<predicate>)` after the columns, in call order. **`ColumnCheck(column, name,
  predicate)`** writes the same clause as part of the already declared column, after its other clauses (`NOT NULL`, `DEFAULT`); a column
  has one column-level check (a second one is a table-level `Check`), and the predicate may name any column of the table. They are
  extensions in `TableConstraints`, beside `ForeignKey`, and are not parameters of `Column` or `DecimalColumn`, whose signatures
  are published and unchanged. A row for which the predicate is false is refused (`ConstraintViolationException` of kind `Check`; on
  PostgreSQL its `ConstraintName` is the name); a row for which it is NULL is accepted, as SQL says. `ISchemaCatalog.ConstraintAsync`
  reports the name as `Check` on both providers. SQLite keeps the library's own unnamed inline CHECKs (JSON validity, decimal fit,
  the int range of an identity key) and writes the named clause after them.
- **`AddCheckConstraint(table, name, predicate, ifNotExists = false)`** adds the check to an existing table; the table comes first, as it
  does for `DropConstraint`. PostgreSQL runs one native `ADD CONSTRAINT` and validates every existing row under the table lock (no
  `NOT VALID`; a long table wants the migration timeouts). SQLite cannot alter a CHECK in place, so it
  [rebuilds the table](#provider-behavior-during-schema-changes): rows are copied and given new rowids, indexes, triggers, views, the
  foreign keys of other tables and every earlier constraint are put back, and the copy is the validation. Rows that violate the
  predicate fail the migration with an error and nothing is changed (the engine's own for the rows and the column; on SQLite the library's own, naming the table, for a name that is already taken and for a table that does not exist) (rows, stored schema or catalogue, migration
  history), and so do a name that any constraint of the table already carries (of any kind), a column the table does not have and a
  table that does not exist. A later rebuild of the same table (an `AddForeignKey`, say) keeps the check as it was written and enforced.
- **`DropCheckConstraint(table, name, ifExists = false)`** drops a check by name and **only a check**: a unique, foreign key or primary
  key constraint that carries the name is refused by name, before any change and with or without `ifExists`, and the message points
  at `DropConstraint`, which drops a constraint of any kind. With `ifExists`, a table that holds no constraint of the name is left
  alone; without it an absent name is the database's error and nothing is changed. On SQLite a table-level check is removed and an
  inline `CONSTRAINT <name> CHECK` clause of a column is cut with the column's other clauses kept; only a named check is found by name
  there. The drop builds the existing `DropConstraint` with its `OnlyKind` set to `Check`, so it has no node of its own.
- **`ifNotExists: true`** adds nothing when the table already holds a constraint of that name, of any kind; the match is the name
  alone (the predicate is never compared). The decision is the catalogue read, inside the PostgreSQL unit and from the stored text on
  SQLite, where a skipped add rebuilds nothing. The guarded add has no static statement (`Render` and `DdlCompiler.Compile` refuse it
  by name), and neither it nor a `DropCheckConstraint` can be a member of a `Script`: both are decided against the live catalogue.
- **No clock and no generated value.** `ColumnValue.Now()` (and a clock plus minutes) and `ColumnValue.NewUuid()` are refused by name at
  the call, and again by the compiler for a hand-built node, on both providers: a CHECK is decided for each row when it is written, SQLite
  refuses a non-deterministic term and PostgreSQL would accept it and then break a dump and restore of the table. A column the predicate names that the table does not
  declare is refused by name when `CreateTable` returns (names are matched exactly); on an existing table it is the engine's error and
  nothing changes.
- **Names.** Check names are one namespace with the other constraints of the table, compared without regard to ASCII case in the neutral
  API: two constraints of one `CREATE TABLE` that carry the same name (a table-level and a column-level check, a unique constraint and
  a foreign key included) are refused by name when the table is declared, and a hand-built `CreateTable` is refused the same way. A
  constraint name, and a column the predicate names, over the provider's identifier limit (63 bytes on PostgreSQL) are refused by name
  before any statement in every form, `DropCheckConstraint` included; SQLite has no limit. A null, empty, blank name, one that holds a
  NUL or a lone surrogate, and a null predicate are refused at the call by parameter name.
- **Same rows on both engines.** The predicate accepts and rejects the same rows on SQLite and PostgreSQL for comparisons of integers,
  decimals and timestamps, text equality, `IN`, `Length` and `Lower` over ASCII, `IS NULL`, `AND`, `OR`, `NOT`, `Coalesce`, a boolean
  and a JSON key read in text order. A `decimal(12,2)` column compares by value on both (`-0.01`, `0`, `0.00`, `0.01`, `1.5`,
  `1.50`, `9.5` against `10.25`, and `9999999999.99` give the same accepted set for `>= 0`, `<> 0`, `IN (1.50, 2)` and `= 1.5`),
  at insert time into a table made with the check and at add time over existing rows. What is engine-defined and not tested for
  parity: the order of text beyond ASCII (collation) and `Lower` of a non-ASCII letter. A JSON key read in number order inside a
  check is not refused; on both engines a number member compares as a number and a missing document or a member that is no number
  makes the predicate NULL, which a check accepts (pinned by the integration tier).
- **`DropColumn`.** A column that carries a column-level check can be dropped on both engines, and the check goes with it. A column a
  **table-level** check names is the engine's own behaviour: PostgreSQL drops the column and the check with it, SQLite refuses (the
  column is used in a table CHECK) and the migration changes nothing; drop the check first.
- **Owned tables.** A check added to, or dropped from, `schema_migrations` and, on SQLite, `orm_object_markers` is
  refused with `LibraryOwnedObjectException`, as any constraint change is.
- **Rollback.** The plain add is reversible: its derived `Down` is `DropConstraint { OnlyKind = Check }`, which refuses a name that now
  carries another kind instead of dropping it. The guarded add is classified unknown and has no derived `Down`. `DropCheckConstraint`
  is lossy: the library does not keep the predicate it removes, so a migration that drops a check writes its own `Down` with
  `AddCheckConstraint` or is `Irreversible`. `CreateTable` with checks stays reversible (its inverse is `DropTable`).
- **Capabilities.** The add asks for `AlterConstraint` (native on PostgreSQL, emulated by the rebuild on SQLite) and for `CatalogGuard`
  when `ifNotExists` is true, the drop for `AlterConstraint`; the terms keep their own (`ExactDecimal` for a decimal, `JsonDocument`
  for a JSON key). No capability was added. `ORMLITE016` reports the members for a provider whose manifest says `None`, and a guarded
  add or a `DropCheckConstraint` is listed for `ORMLITE017` when the migration is declared `Reversible`.
- **Schema diff.** The schema diff does not read CHECK constraints; a table made with checks is read as if it had none.

**Known limits (a node built by hand).** A column qualified by an alias inside a hand-built `CheckDef` passes the undeclared-column rule of the
builder and is the engine's error when the migration runs, and a `BareLit` or `RawSql` inside one is written as given, as for `Raw`.

**Provider-realised nodes.** The nodes the providers lower to (`Pg*` on PostgreSQL, `Sqlite*` on SQLite, for example
`PgComment`, `PgCreateTrigger`, `PgRaise`) carry statement text as built, apart from their names. These members are
names, held by `Validate` and `Compile` to the text rule and, on PostgreSQL, to 63 bytes (each dot-separated part of a
function or relation name on its own): `PgPlainIndex.IndexName` and `.Table`, `PgCreateTrigger.TriggerName`, `.Table`
and `.Function`, `PgReplaceConstraint.Table` and `.Dropped`, `PgCall.Function`, `PgRelation.Relation` and `.Alias`, and
the `PgName` that is the subject of a `PgComment`. These are statement text and are never refused for their length,
because no rule can tell a name from text in them: `PgName` elsewhere, `PgCast.Type`, `PgDeclare`, `PgQuery.Into`,
`PgSetLocal.Setting`, `PgBlock.Tag`, `PgDataLiteral`, `RawSql`, `BareLit`, `SqliteStored` and `SqlitePragma` (the
trigger event of `PgCreateTrigger` is statement text too). A node of the common set that a provider-realised node holds
as a child (for example a `StringLit`, a `TableRef`, a `ColumnRef` or an `Aliased`, in a `PgComment`, a `PgRaise`, a
`PgPerform` or a `PgQuery`) is walked and held as everywhere (ORML-399). A NUL or a lone surrogate in a string member
the serializer writes as a quoted name or as a string literal (for example `SqliteRenameTable.From`) is refused at
`Compile`. The one exception for `BareLit` is the default of a hand-built `AlterColumn`, held to a plain finite number
(ORML-399, see [Change a column](#change-a-column)).
`PgComment.ObjectKind` is the exception that is held to a closed set (TABLE, COLUMN, VIEW, MATERIALIZED VIEW, INDEX,
TRIGGER, SEQUENCE; anything else is an `ArgumentException` named `node`), because it is written as a bare word.

### Build an index without blocking writes (PostgreSQL)

`MigrationBuilder.CreateIndexConcurrently` and `CreateUniqueIndexConcurrently` take the index name, the table and either
column names or `IndexTerm` values, and PostgreSQL builds the index with `CREATE [UNIQUE] INDEX CONCURRENTLY IF NOT
EXISTS`. `CreateIndex` and `CreateUniqueIndex` are unchanged and still lock the table against writes. A `CreateIndex`
node built by hand asks for the same build with `Concurrently = true`.

```csharp
public override void Up(MigrationBuilder b) =>
    b.CreateIndexConcurrently("ix_items_email", "items", "email");
```

**PostgreSQL only.** The build is the capability `OnlineIndex`. SQLite states it `None`: a migration that asks for it is
refused by name before any statement of any pending version runs, and `ORMLITE016` reports the call at build time.

**One operation per migration.** The build commits on its own, so it cannot be rolled back with anything else. Each of
these is refused by name before any pending version runs: an online index beside another operation or a second online
index, one nested in a `Script`, a migration that also declares `LockTimeout` or `StatementTimeout`, a `ReconcileIndex`
that asks for it, and a provider whose run plan is not exclusive. The indexes the library generates (the baseline and the
reconciliation of `[Index]`) are built as before, inside their transaction.

**How it runs.** No transaction is opened. The runner reads the catalogue, builds the index with no command timeout (the
connection's `Command Timeout` does not cut it), checks that the index is valid and only then records the version.
The server's `statement_timeout` and `lock_timeout` still apply, `lock_timeout` to the waits for older transactions
too, and either one can cancel the build and leave an invalid index that every later run refuses until it is dropped.
The migration cannot declare them, so set both to `0` for the role or connection that runs migrations.

- A valid index of that name on that table is adopted: nothing is built and the version is recorded. This covers a run
  that stopped between the build and the record. The definition of the existing index is not compared.
- A build that fails, on duplicates under a unique index for one, leaves an invalid index and no history row. The next
  run refuses it by name. The library never drops it, because a build still running in another
  session looks the same. When none runs, drop it (`DROP INDEX CONCURRENTLY "ix_items_email"`), remove the cause and run
  the migration again.
- An index of that name on another table, and a partitioned parent table, are refused by name before the build.

**What waits.** The build waits for transactions that are older than it: while a `REPEATABLE READ` transaction that had
read the table stayed open, the build waited in the phase `waiting for old snapshots` and an insert into the table went
through. The build stays open for as long as such a transaction does.

**A second runner**, `SchemaDiffFixtureRunner` and `DevelopmentSchemaSync` included, waits for the run lock in transactions of 100 milliseconds each, so the build does not wait for it
and both runs complete. It still gives up at its connection's `Command Timeout` (30 seconds by default) and at a
`lock_timeout` set for its session, as behind any long migration. A runner of an earlier release of the library waits
inside one transaction, and the build can deadlock with it: start none while a build runs.

**Down** is the plain `DropIndex`, inside a transaction, and locks as any index drop does.

**Not proven.** No test runs against a physical standby.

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
A trigger drop on SQLite is planned the same way, against the triggers of the stated table (see [Drop a trigger or a function](#drop-a-trigger-or-a-function)).
An index asked for with `CreateIndexConcurrently` is built on PostgreSQL outside a transaction and refused by name on SQLite
(see [Build an index without blocking writes](#build-an-index-without-blocking-writes-postgresql)).

**Which table a SQLite rebuild changes (ORML-442).** SQLite folds the case of ASCII letters in a table name and of nothing
else, so a database may hold the tables `é` and `É`. Every rebuild (`AlterColumn`, `AddColumn` with an expression default,
`AddForeignKey`, `DropForeignKey`, `AddConstraint`, `DropConstraint`, `ConvertForeignKeyAction`) finds its table with that
fold (`SqliteNames.Same`) and the names are not the same under it, so a call naming `É` rebuilds `É` and leaves `é` as
stored, whichever of the two was declared first. The same fold decides which indexes, triggers and views belong to the table
(the indexes and triggers of `é` are neither taken apart nor put back by the rebuild of `É`), and the scan for readers of a
changed column reads the views, triggers, indexes and foreign keys of the table that was rebuilt, so a type change of `É`
under a view over `é` is not refused, and under a view over `É` is refused by name. A table is found by its exact name or one
that differs from it by ASCII case only; no call is refused for the twin that exists. A rebuild also refuses, by the name of
the column and before any statement, a table whose catalogue lists a column that the stored definition, as the library reads
it, does not name (the copy would leave it out and lose its values); the library's reading of a stored definition follows
SQLite's, so this is a guard against a stored definition the library cannot read, not a case a valid table meets.
The same fold names a foreign key in `ISchemaCatalog.ForeignKeysAsync` (by its parent table and columns) and decides, in the
generated index reconciliation, whether a guard column is present and which stored index a `CREATE` is compared with.

## Revert and audit migrations

`MigrationRunner.RevertAsync` runs a migration's declared or derived `Down` and forgets
its version on either provider; a migration declared `Irreversible` is refused by name before anything runs, and the
generated baseline (it would drop every managed table with its rows) and the generated index reconciliation are
declared `Irreversible`. A declaration that is not a named member of `Reversibility` is refused the same way, and
`MigrationRunner.RunAsync` refuses it, a blank version and a default entry before any statement.
`MigrationOps.Audit(contribution, provider)` compares a hand-built entry's declaration with its operations (a
`Reversible` entry that holds an operation with no inverse and no `Down`, an `Irreversible` entry whose every operation
can be inverted); the runner does not refuse on a finding, so call it from a startup check or a test of your own. The
schema-diff fixture and the development-sync baseline read each contribution's `Nodes` and ignore the precedence of
`Plan` (the baseline passes a contribution with no `Nodes` through unchanged, so a `Plan`-only one is not
baselined); a hand-built contribution cannot reach either, because the contributions they read come from `OrmSchema`
with both `Nodes` and `Plan` set, and sharding refuses a `Plan`-only contribution by name.

## Recover generated migrations

Recovery plan of the two generated `Irreversible` entries (the migrations are applied by `MigrateAsync`, which a
deployment already authorises; none of them records the state it replaced):

- **Baseline (`0000_...`)** creates the managed tables and join tables with `CREATE TABLE IF NOT EXISTS`, so it
  touches no existing row. Its inverse would drop every managed table with its rows, which is why it is not
  reversible. Recovery: restore the database from a backup; on an empty database running the migration again creates
  the tables.
- **Index reconciliation (`9900_orm_index_reconcile_...`)** repairs index definitions only: it drops an index whose
  definition drifted and creates it again, and touches no table data. Recovery: migrate again (the version changes when
  the set of declared indexes changes) or recreate the index by hand from its declaration.

## How reconciliation versions are assigned

The version name of `9900_` carries a hash of what the assembly declares: the index reconcile the set of declared
indexes (table, index name, uniqueness, live column, columns, terms and filter). The hash is computed by the core from
those declarations alone, so the name is
the same whichever providers the process loads. An earlier build hashed the statements the PostgreSQL provider rendered whenever
that provider was loaded, so a PostgreSQL database created by that build carries the other name;
`MigrateAsync` there finds the version unrecorded, runs it once and records the new name beside the old row, and
the next run does nothing. The reconcile is written to be run again (an index is only dropped when its stored definition
drifted from the declaration), so the one repeated run changes nothing that is already right. SQLite already used the
declaration hash.

**The index reconcile is renamed once for a set with an index filter (ORML-353).** The identity text of a filter became typed and
unambiguous (see [Partial indexes](#partial-indexes)), and the outer parts of an index (table, index name, live column and
columns) are written with the backslash, comma and bar escaped, so the hash of a set that holds an index with a filter, or a
name with one of those three characters, is not the hash it had. `MigrateAsync` on a database that ran the reconcile under
the old name finds the new version unrecorded, runs it once and records it beside the old row; the run is idempotent, so an
index that already stands as declared is left alone, one whose stored definition drifted is dropped and created again (on
SQLite that includes a filter written with the bare word `true` or `false`, which is replaced by `1` or `0`), and the next run
does nothing. A set with no filter, and names without those characters, keep their hash and their version.
