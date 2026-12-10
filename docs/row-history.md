# Soft delete and row history

[Documentation](README.md)

Soft delete hides a row from ordinary queries and keeps it in its table. Use `IncludingDeleted()` to include it in query
results. In this release the library keeps no row history: a `[SoftDelete]` entity has the mode `Off`, and a restore is
refused by name. See the [runnable demo](../demo/README.md#soft-delete-and-the-refused-restore).

## History modes

`RowHistoryMode` has two members, `Off` and `Orm`. A `[SoftDelete]` entity takes its mode from `History = ...` on the attribute (`[SoftDelete(History = RowHistoryMode.Off)]`), else from the `OrmLiteRowHistory` [build property](build-properties.md#row-history-mode-property), else it is `Off`. The mode is explicit when the attribute names `History` or the property is not empty; an entity whose mode is implicit gets the warning [`ORMLITE067`](generator-diagnostics.md#soft-delete), which names the entity and the two ways to silence it (declare `History = RowHistoryMode.Off`, or set `OrmLiteRowHistory` to `Off`). The warning ships in the first minor release with the default `Off` and is removed in the minor release after it; under `TreatWarningsAsErrors` an implicit declaration fails the build.

`Orm` keeps every version of a row in the entity's own table. The library writes the versions; there are no triggers. The table is created in that mode (see [Existing tables](#existing-tables)) with five hidden columns: `_ver` (the version, from 1), `_cur` (1 on the current version, NULL on a superseded one), `_at`, `_actor` and `_tx`. The primary key is the entity key plus `_ver`, and a unique index over the key plus `_cur` allows one current version of a key. A unique index the entity declares gets `_cur` as its last column. The hidden columns are not members of the model: no entity, projection or generated type carries them.

An ordinary query sees current versions only: the library adds `_cur = 1` to every read, join, subquery and aggregate of an `Orm` table, beside the live term of a soft-deleted entity. `IncludingVersions()` on a query lifts the `_cur` term, `IncludingDeleted()` lifts the live term, and the two combine. `IncludingVersions()` is a read switch: a write of that query throws `ArgumentException`, and on an entity that is not in mode `Orm` it throws `RowHistoryModeException` with the reason `Disabled`. Both are sugar over the flags of `QueryScope`, which `StatementCompiler.Compile` takes as its last argument (`None`, `IncludeDeleted`, `IncludeVersions`, combined with `|`). The terms are added in one place, when the statement is compiled; a statement written as raw text (`RawSql`, `BareLit`, a bare table name) is not rewritten.

A write of an `Orm` row runs as separate statements in one transaction (the unit of work's, or its own): the keys of the matched current rows are read, their `_cur` is set to NULL, and the new version is inserted from the old row with the new values and `_ver` + 1. A soft delete is such a write. A hard delete (`PurgeAsync`) removes every version of the key. A write that matches no row writes nothing; a single-key write that finds its row flipped by a concurrent writer throws `RowVersionConflictException`. An `UPDATE ... RETURNING` of an `Orm` entity is refused. An upsert of such an entity is not available yet.

### Existing tables

`Orm` applies to tables created in that mode. The library generates no migration of an existing table to or from `Orm`; converting one is a manual migration of the database administrator: add `_ver BIGINT NOT NULL DEFAULT 1`, `_cur INTEGER NULL DEFAULT 1`, `_at` (a timestamp, not null, default now), `_actor` and `_tx`; make the primary key (key, `_ver`); create a unique index over (key, `_cur`). A foreign key to an `Orm` table needs a composite key over (key, `_cur`) and a marker column in the child; the library does not create it yet, and building the migrations of a schema that has foreign keys and an `Orm` entity throws `RowHistoryModeException` with the reason `NotAvailable`. Superseded versions stay until the administrator prunes them.

The former mode `Trigger` is removed. `RowHistoryMode.Trigger` no longer compiles, the build property value `Trigger` fails the build with [`ORMLITE064`](generator-diagnostics.md#build-configuration), and a `History` value that is not a mode (an integer cast) fails with [`ORMLITE065`](generator-diagnostics.md#soft-delete).

## What `Off` means

An entity in mode `Off` has no history table, no trigger, no function, no actor stamp and no object marker for history. Soft delete itself works: a delete sets the soft-delete column, ordinary queries hide the row, `IncludingDeleted()` shows it, the trash list reads it and a purge removes it.

The trash list (`SoftTrashRead.ListAsync`) returns `ActorUserId`, `ActorKind`, `XactId` and `ChangedAt` of every row as `null`, because nothing records who deleted a row or when in which transaction.

## Restore is refused

`Query<T>.RestoreAsync` throws `RowHistoryModeException` for an entity in mode `Off`, which in this release is every `[SoftDelete]` entity. The exception is thrown before any SQL is sent, so nothing changes, and it names the `Table`, the `Mode` and the `Reason`, which is `RowHistoryRefusal.Disabled` here (`RowHistoryRefusal.NotAvailable` is the reason `OrmSchema.Contributions` gives for `Orm`). The tenant argument is checked first (see below).

## What was removed

The history API is gone: `RowHistoryRead`, `RowHistoryVersion`, `RowHistoryRevert`, `RevertRowLock`, the batch restore `SoftRestore` (`SoftRestoreRow`, `SoftRestorePlan`, `SoftRestoreRootState`, `SoftRestoreException`), `RowHistoryDdl`, `RowHistoryTable`, `EntityDescriptor.HistoryTable()` and `OrmSchema.HistoryTables`. So are the trigger mode and what it needed: the capability `RowHistoryTriggers`, the `row_history` table support, the capture function and triggers on both providers, `ISqlProvider.StampActorAsync` and `ClearActorAsync`, `OrmLiteSettings`, the build property `OrmLiteActorSetting`, the SQLite functions `orm_actor`, `orm_tx` and `orm_tx_at`, and the migration `9900_orm_history_reconcile_*`. The [changelog](../CHANGELOG.md) lists each one. Nothing is recorded in this release, so a change made by raw SQL or by another tool is not recorded either.

## Databases that already hold the old objects

A database created with release 0.1.0 may still hold the `row_history` table, on PostgreSQL the function `row_history_capture` with the triggers `row_history_u` and `row_history_d`, and on SQLite the triggers `orm_history_<table>_u` and `orm_history_<table>_d`. The library no longer creates, reads, writes, checks or drops any of them; they are the database administrator's matter. A leftover SQLite trigger calls `orm_actor` and `orm_tx`, which the library no longer registers, so every `UPDATE` of that table fails with "no such function" until the administrator drops the trigger. A leftover PostgreSQL trigger keeps writing `row_history` with a `NULL` actor, because the library no longer sets the actor setting.

## Tenant scoping

The trash list, the restore and the purge by key filter on the entity's tenant column; a wrong tenant finds nothing and changes nothing. A `Platform` entity takes no tenant, and a call that passes one is refused with `InvalidOperationException`. A call that gives no tenant for a tenant entity, and an entity that names no tenant column, are refused with `InvalidOperationException`, so a missing scope never widens a statement to every tenant.

See the [soft delete and restore demo](../demo/README.md#soft-delete-and-the-refused-restore).
