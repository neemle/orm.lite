# Soft delete and row history

[Documentation](README.md)

Soft delete hides a row from ordinary queries and keeps it in its table. Use `IncludingDeleted()` to include it in query
results. A `[SoftDelete]` entity in mode `Off` keeps no row history and its restore is refused by name; in mode `Orm`
the table keeps every version and a restore writes a new one. See the
[runnable demo](../demo/README.md#soft-delete-and-the-refused-restore).

## History modes

`RowHistoryMode` has two members, `Off` and `Orm`. A `[SoftDelete]` entity takes its mode from `History = ...` on the attribute (`[SoftDelete(History = RowHistoryMode.Off)]`), else from the `OrmLiteRowHistory` [build property](build-properties.md#row-history-mode-property), else it is `Off`. The mode is explicit when the attribute names `History` or the property is not empty; an entity whose mode is implicit gets the warning [`ORMLITE067`](generator-diagnostics.md#soft-delete), which names the entity and the two ways to silence it (declare `History = RowHistoryMode.Off`, or set `OrmLiteRowHistory` to `Off`). The warning ships in the first minor release with the default `Off` and is removed in the minor release after it; under `TreatWarningsAsErrors` an implicit declaration fails the build.

`Orm` keeps every version of a row in the entity's own table. The library writes the versions; there are no triggers. The table is created in that mode (see [Existing tables](#existing-tables)) with five hidden columns: `_ver` (the version, from 1), `_cur` (1 on the current version, NULL on a superseded one), `_at`, `_actor` and `_tx`. The primary key is the entity key plus `_ver`, and a unique index over the key plus `_cur` allows one current version of a key. A unique index the entity declares gets `_cur` as its last column. The hidden columns are not members of the model: no entity, projection or generated type carries them.

An ordinary query sees current versions only: the library adds `_cur = 1` to every read, join, subquery and aggregate of an `Orm` table, beside the live term of a soft-deleted entity. `IncludingVersions()` on a query lifts the `_cur` term, `IncludingDeleted()` lifts the live term, and the two combine. `IncludingVersions()` is a read switch: a write of that query throws `ArgumentException`, and on an entity that is not in mode `Orm` it throws `RowHistoryModeException` with the reason `Disabled`. Both are sugar over the flags of `QueryScope`, which `StatementCompiler.Compile` takes as its last argument (`None`, `IncludeDeleted`, `IncludeVersions`, combined with `|`). The terms are added in one place, when the statement is compiled; a statement written as raw text (`RawSql`, `BareLit`, a bare table name) is not rewritten.

A write of an `Orm` row runs as separate statements in one transaction (the unit of work's, or its own): the key and `_ver` of each matched current row are read, then `_cur` is set to NULL on exactly those versions (a flip bound to the version that was read), and the new version is inserted from the old row with the new values and `_ver` + 1. A soft delete is such a write, and so is `RestoreAsync`: it writes a new version that copies the deleted one with the soft-delete column cleared, and a restore into a live twin of a live-only unique index fails with the database's own error and leaves the row as it was. A hard delete (`PurgeAsync`) removes every version of the key. A write that matches no row writes nothing. A write whose flip finds fewer rows than were read, because a concurrent writer superseded one of them in between, throws `RowVersionConflictException` and writes nothing: read the row again and retry. Inside a unit of work the pair runs under a savepoint, so a failed write that the caller catches leaves the key with its current version, and a unit that commits afterwards commits what it had written before. An `UPDATE ... RETURNING` or `DELETE ... RETURNING` of an `Orm` entity is refused with `NotSupportedException`. An upsert of such an entity is not available yet: the database refuses the conflict target.

A read of an `Orm` entity lists the model columns, never `*`, so the reader of a read never carries a hidden column. A graph read (`ToGraphListAsync`), the generated relation loaders and a many-to-many loader read the current version of a related `Orm` entity, once. The hierarchy walks (`AncestorsAsync`, `DescendantsAsync`) follow the parent links of current versions only and, as for an entity in mode `Off`, cross a soft-deleted row; `IncludingVersions()` lets the walk follow every version.

A typed statement (`OrmContext.ExecuteAsync`, `ScalarAsync` and `RowsAsync` of a `Node`) reads the current version of an `Orm` table like every other read, and still sees soft-deleted rows. A typed `UPDATE`, `DELETE`, `UpdateData`, `DeleteDataWhere` or an insert with a conflict update of an `Orm` table is refused with `RowHistoryModeException` (reason `NotAvailable`) before any command, because it would change the current row in place and write no version; a plain typed `INSERT` writes a first version. A statement compiled by hand with `StatementCompiler.Compile` follows the same rule: a read gets the current-version term, and an `UPDATE`, `DELETE`, `UpdateData`, `DeleteDataWhere` or insert with a conflict update of an `Orm` table is refused with `RowHistoryModeException` (reason `NotAvailable`, naming the table and the operation) before any text is written; a statement that does not name an `Orm` table compiles as before. The row forms of `OrmExec` (`UpdateAsync`, `DeleteAsync`) and the generated entity forms write versions. A graph save and an orphan replacement that would update or delete an `Orm` row in place never do: where the generator binds no such entity they are refused with `UnsupportedMapping` (`GraphSaveError`, `OrphanError`), and a statement they compile for an `Orm` table is refused as above. A column named in `[Unversioned]` does not change the write: every write of an `Orm` row writes a new version.

### Views, migrations and table reads

A view created over an `Orm` table (`CreateView`, `ReplaceView`, `CreateViews`, materialized or not) is written by the same one pass as every read: its text carries the current-version term (`_cur = 1`) and the live term of a soft-delete column, on SQLite and PostgreSQL, and the stored marker of the view is the hash of that text, so a change of the history mode of a table makes the marker differ and the next diff recreate the view. A migration data operation does not take part in the history: `UpdateData`, `DeleteDataWhere`, `DeleteData`, an `InsertSelect` with a conflict update of an `Orm` table, and an `InsertSelect` whose source reads an `Orm` table (it would copy every stored version) are refused with `RowHistoryModeException` (reason `NotAvailable`, naming the table) before the statement runs, and the migration unit is rolled back. The refusal applies to a table the model keeps as `Orm` and that, in the live catalogue, carries both `_ver` and `_cur`; a table of the model that does not carry them yet (a migration that runs before the table became an `Orm` table) is changed as before, so a historical migration still runs on a fresh database, and a table the model does not know is not checked. `InsertData` and an `InsertSelect` into an `Orm` table write first versions. `ReadTableAsync` and `StreamTableAsync` of a table by name return the current version of each row and none of the hidden columns `_ver`, `_cur`, `_at`, `_actor` and `_tx`; a `Where` or an `OrderBy` that names one of them is refused as an unknown column. `PurgeAsync` removes every version of a key and returns the number of keys purged, both for a predicate and for a list of keys.

### Every path, on an `Orm` table

| Path | Behaviour |
| --- | --- |
| `Query<T>` reads, counts, aggregates, exists, locks, streams, joins, CTEs, hierarchies | current version only (`IncludingVersions` shows the rest) |
| generated `Get`, `Load<Navigation>Async`, graph reads, relation loaders, one-to-one lookups | current version only |
| `Query<T>` `UpdateAsync`, `DeleteAsync`, `RestoreAsync`, the entity forms, the `OrmExec` row forms | write a new version |
| `Query<T>.PurgeAsync` (predicate or keys) | removes every version, returns the keys purged |
| `Query<T>` insert, `InsertManyAsync` | write a first version |
| `Query<T>.UpsertAsync` with `OnConflict.DoUpdate` | refused by name (`RowHistoryModeException`) |
| `Query<T>.UpdateReturningAsync` | refused (`NotSupportedException`) |
| typed statements (`OrmContext.ExecuteAsync`, `ScalarAsync`, `RowsAsync`) | reads current version; update, delete, conflict update refused by name |
| `StatementCompiler.Compile` by hand | reads current version; update, delete, conflict update refused by name |
| `ReadTableAsync`, `StreamTableAsync` | current version, no hidden column |
| graph save, orphan replacement | refused (`UnsupportedMapping`), nothing written |
| migration `CreateView`, `ReplaceView`, `CreateViews` | the view carries the current-version term |
| migration `UpdateData`, `DeleteDataWhere`, `DeleteData`, conflict-update or `Orm`-reading `InsertSelect` | refused by name when the model keeps the table as `Orm` and it carries `_ver` and `_cur` |
| migration `InsertData`, `InsertSelect` into the table | write first versions |
| migration `Raw`, the text of `Render` | not checked: the caller owns the text |
| SQLite table rebuild, schema diff, schema sync | not applicable: they copy or change the table as stored, every version included |
| sharded tables | not applicable: a soft-delete entity cannot be sharded |

### Existing tables

`Orm` applies to tables created in that mode. The library generates no migration of an existing table to or from `Orm`; converting one is a manual migration of the database administrator: add `_ver BIGINT NOT NULL DEFAULT 1`, `_cur INTEGER NULL DEFAULT 1`, `_at` (a timestamp, not null, default now), `_actor` and `_tx`; make the primary key (key, `_ver`); create a unique index over (key, `_cur`). A foreign key to an `Orm` table needs a composite key over (key, `_cur`) and a marker column in the child; the library does not create it yet, and building the baseline or the migrations of a schema that has foreign keys and an `Orm` entity throws `RowHistoryModeException` with the reason `NotAvailable`. Superseded versions stay until the administrator prunes them.

The former mode `Trigger` is removed. `RowHistoryMode.Trigger` no longer compiles, the build property value `Trigger` fails the build with [`ORMLITE064`](generator-diagnostics.md#build-configuration), and a `History` value that is not a mode (an integer cast) fails with [`ORMLITE065`](generator-diagnostics.md#soft-delete).

## What `Off` means

An entity in mode `Off` has no history table, no trigger, no function, no actor stamp and no object marker for history. Soft delete itself works: a delete sets the soft-delete column, ordinary queries hide the row, `IncludingDeleted()` shows it, the trash list reads it and a purge removes it.

The trash list (`SoftTrashRead.ListAsync`) returns `ActorUserId`, `ActorKind`, `XactId` and `ChangedAt` of every row as `null`, because nothing records who deleted a row or when in which transaction.

## Restore

`Query<T>.RestoreAsync` of an entity in mode `Orm` writes a new version (see [History modes](#history-modes)) and returns the number of rows restored. It throws `RowHistoryModeException` for an entity in mode `Off`, which keeps no version to restore from. The exception is thrown before any SQL is sent, so nothing changes, and it names the `Table`, the `Mode` and the `Reason`, which is `RowHistoryRefusal.Disabled` here (`RowHistoryRefusal.NotAvailable` is the reason for a schema with foreign keys and an `Orm` entity, and for a typed write of an `Orm` table). The tenant argument is checked first (see below).

## What was removed

The history API is gone: `RowHistoryRead`, `RowHistoryVersion`, `RowHistoryRevert`, `RevertRowLock`, the batch restore `SoftRestore` (`SoftRestoreRow`, `SoftRestorePlan`, `SoftRestoreRootState`, `SoftRestoreException`), `RowHistoryDdl`, `RowHistoryTable`, `EntityDescriptor.HistoryTable()` and `OrmSchema.HistoryTables`. So are the trigger mode and what it needed: the capability `RowHistoryTriggers`, the `row_history` table support, the capture function and triggers on both providers, `ISqlProvider.StampActorAsync` and `ClearActorAsync`, `OrmLiteSettings`, the build property `OrmLiteActorSetting`, the SQLite functions `orm_actor`, `orm_tx` and `orm_tx_at`, and the migration `9900_orm_history_reconcile_*`. The [changelog](../CHANGELOG.md) lists each one. Nothing is recorded in this release, so a change made by raw SQL or by another tool is not recorded either.

## Databases that already hold the old objects

A database created with release 0.1.0 may still hold the `row_history` table, on PostgreSQL the function `row_history_capture` with the triggers `row_history_u` and `row_history_d`, and on SQLite the triggers `orm_history_<table>_u` and `orm_history_<table>_d`. The library no longer creates, reads, writes, checks or drops any of them; they are the database administrator's matter. A leftover SQLite trigger calls `orm_actor` and `orm_tx`, which the library no longer registers, so every `UPDATE` of that table fails with "no such function" until the administrator drops the trigger. A leftover PostgreSQL trigger keeps writing `row_history` with a `NULL` actor, because the library no longer sets the actor setting.

## Tenant scoping

The trash list, the restore and the purge by key filter on the entity's tenant column; a wrong tenant finds nothing and changes nothing. A `Platform` entity takes no tenant, and a call that passes one is refused with `InvalidOperationException`. A call that gives no tenant for a tenant entity, and an entity that names no tenant column, are refused with `InvalidOperationException`, so a missing scope never widens a statement to every tenant.

See the [soft delete and restore demo](../demo/README.md#soft-delete-and-the-refused-restore).
