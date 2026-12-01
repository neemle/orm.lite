# Database maintenance

[Documentation](README.md)

`OrmContext.Maintenance` runs simple maintenance commands on the context's database, so you never send raw `PRAGMA` or
maintenance SQL. The methods are database-neutral: you ask for a checkpoint, a VACUUM, an ANALYZE, a REINDEX or an
integrity check, and the provider decides how its engine does it. Nothing runs on its own.

| Operation | Method | SQLite | PostgreSQL |
| --- | --- | --- | --- |
| Checkpoint | `CheckpointAsync` | `PRAGMA wal_checkpoint(TRUNCATE)` | refused |
| VACUUM | `VacuumAsync` | checkpoint, then `VACUUM` | `VACUUM` |
| ANALYZE | `AnalyzeAsync` | `ANALYZE main` or `ANALYZE main.<table>` | `ANALYZE` or `ANALYZE <table>` |
| REINDEX | `ReindexAsync` | `REINDEX`, `REINDEX main.<table>` or `REINDEX main.<index>` | `REINDEX DATABASE`, `REINDEX TABLE <table>` or `REINDEX INDEX <index>` |
| Integrity check | `CheckIntegrityAsync` | `PRAGMA integrity_check(N+1); PRAGMA foreign_key_check;` | refused |

## How every call runs

1. The request is validated. Every request may be null and has an optional `Timeout`; a `Timeout` of zero or less
   throws `ArgumentOutOfRangeException`.
2. An operation the provider does not support throws `CapabilityNotSupportedException` before any connection opens. A
   provider that does not implement `IMaintenanceProvider` is refused the same way. The capabilities are listed in
   [the capability matrix](providers.md#capability-matrix).
3. An operation that writes (checkpoint, VACUUM, ANALYZE, REINDEX) takes the writer gate exactly as an ordinary ORM
   write does: on SQLite it waits up to the busy timeout and throws the same exception when the gate stays taken; on
   PostgreSQL there is no gate. The integrity check only reads and takes no gate.
4. The command runs on its own connection from the Ops lane, outside any transaction. The cancellation token goes to
   the gate, the open and the command. `Timeout` is the driver's `CommandTimeout`, in whole seconds rounded up; without
   it the driver's default applies. A SQLite table-scope `AnalyzeAsync` runs two commands on that one connection, the
   table check and then the `ANALYZE`, and `Timeout` applies to each, so such a call can wait up to twice `Timeout`.
   On SQLite the driver runs commands synchronously, so while another connection holds the database's write lock a
   writing call can block the calling thread for up to its timeout (the request's `Timeout`, else the driver's default)
   before its task is returned, then completes or throws `SqliteException` unchanged.
5. The provider reads the command's answer and the call returns the result.

Each call ends in one of three ways:

- a result, which is `Completed` unless the command itself answered otherwise (`MaintenanceStatus.Busy` for a SQLite
  checkpoint a reader still needs, `IssuesFound` for an integrity check);
- the exception of the gate, the open, the command or the cancellation, which propagate unchanged;
- `MaintenanceUnexpectedResponseException` when the database answers in a way the provider does not recognise. The
  library never guesses what such an answer means.

`result.ThrowIfNotComplete()` turns a result that is not `Completed` into `MaintenanceIncompleteException`. The
operation's own command is reported to [diagnostics](diagnostics.md) as one `StatementKind.Maintenance` event naming
its operation. The SQLite table-scope `ANALYZE` check (see [ANALYZE](#analyze)) is not reported, and a call that fails
it reports no event.

## Checkpoint

`CheckpointAsync` writes the SQLite write-ahead log back into the database file and empties the log. It returns
`Completed`, or `Busy` when another connection still reads from the log; call it again once that reader is done. A
database that is not in WAL mode has nothing to write back and returns `Completed`. PostgreSQL refuses it
(`Capability.Checkpoint` is `None`).

```csharp
var result = await db.Maintenance.CheckpointAsync();
if (result.Status == MaintenanceStatus.Busy) { /* a reader holds the log; try again later */ }
```

The [runnable maintenance case](../demo/MaintenanceDemo.cs) checks a committed [note](../demo/Note.cs) before and after
the call. The same [demo entry point](../demo/Program.cs) checks SQLite completion and the typed PostgreSQL refusal.
See [the run commands](../demo/README.md#checkpoint-a-scratch-database).

## VACUUM

`VacuumAsync` reclaims free space, and what that means depends on the provider. On SQLite it rebuilds the database
file, returning free pages to the operating system. On PostgreSQL it runs plain `VACUUM`, which makes the space of dead
rows reusable and may truncate empty pages at the end of a table, but does not rebuild tables or return most of the
space to the operating system. On SQLite it first runs the checkpoint, under the same gate on the same connection:
when the checkpoint answers `Busy`, VACUUM is not sent and the result is `Busy`.

```csharp
(await db.Maintenance.VacuumAsync(new VacuumRequest { Timeout = TimeSpan.FromMinutes(5) })).ThrowIfNotComplete();
```

The [runnable VACUUM case](../demo/MaintenanceDemo.cs) checks that the retained [note](../demo/Note.cs) is intact and
the deleted note stays absent. See [the SQLite and PostgreSQL run commands](../demo/README.md#vacuum-a-scratch-database).

## ANALYZE

`AnalyzeAsync` refreshes the planner statistics of one table, or of the whole database when `Table` is null. Data is
never changed. A table that does not exist fails with the database's own error. On SQLite an index shares the
table's namespace, and `ANALYZE main.<name>` also accepts an index name, so the library first runs
`SELECT 1 FROM main.<table> LIMIT 0` on the same connection under the same writer-gate entry: a missing table fails
there with SQLite's own "no such table" and nothing is analyzed, even when an index of that name exists on another
table. That check is not a diagnostics event, so a call that fails it reports none. The check has known limits: the
target must be one that can be queried (a table or a view), so a view over an absent table or a virtual table whose
module is not available fails at the check; a change made by another connection between the check and the `ANALYZE`
is not covered; an eponymous virtual table named like an index (such as `json_each`) is not covered; and a view of that
name passes the check while `ANALYZE` does nothing for it.

```csharp
await db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = NoteOrm.Descriptor });
```

## REINDEX

`ReindexAsync` rebuilds the indexes of one table (`Table`), one index (`Index`), or the whole database when both are
null. Naming both throws `ArgumentException`. Table data is preserved. A name resolves as in every other ORM
statement; a missing table or index fails with the database's own error.

```csharp
await db.Maintenance.ReindexAsync(new ReindexRequest { Index = NoteOrm.Descriptor.Indexes[0] });
```

## Integrity check

`CheckIntegrityAsync` checks the SQLite file's structure and its foreign keys in one command. It returns `Completed`
with no findings, or `IssuesFound` with the first `MaxFindings` (default 100, 1 to 10 000) findings: SQLite's own
messages, verbatim, and one sentence per foreign-key violation (`<table> row <rowid> references a missing row in
<parent> (foreign key <id>)`). `Truncated` is true when there were more. A file that is not a database fails with the
database's own error. PostgreSQL refuses it (`Capability.IntegrityCheck` is `None`); use `amcheck` or `pg_amcheck`
there.

```csharp
var report = await db.Maintenance.CheckIntegrityAsync(new IntegrityCheckRequest { MaxFindings = 20 });
foreach (var finding in report.Findings) Console.WriteLine(finding.Message);
```
