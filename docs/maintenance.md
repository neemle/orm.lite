# Database maintenance

[Documentation](README.md)

`OrmContext.Maintenance` runs simple maintenance commands on the context's database. You ask for a checkpoint through the API, and the provider decides how its
engine does it. Nothing runs on its own.

| Operation | Method | SQLite | PostgreSQL |
| --- | --- | --- | --- |
| Checkpoint | `CheckpointAsync` | `PRAGMA wal_checkpoint(TRUNCATE)` | refused |

## How every call runs

1. The request is validated. Every request may be null and has an optional `Timeout`; a `Timeout` of zero or less
   throws `ArgumentOutOfRangeException`.
2. An operation the provider does not support throws `CapabilityNotSupportedException` before any connection opens. A
   provider that does not implement `IMaintenanceProvider` is refused the same way. The capabilities are listed in
   [the capability matrix](providers.md#capability-matrix).
3. A checkpoint takes the writer gate exactly as an ordinary ORM write does. On SQLite it waits up to the busy
   timeout and throws the same exception when the gate stays taken.
4. The command runs on its own connection from the Ops lane, outside any transaction. The cancellation token goes to
   the gate, the open and the command. `Timeout` is the driver's `CommandTimeout`, in whole seconds rounded up; without
   it the driver's default applies. On SQLite the driver runs commands synchronously, so while another connection holds
   the database's write lock a writing call can block the calling thread for up to its timeout (the request's
   `Timeout`, else the driver's default) before its task is returned, then completes or throws `SqliteException`
   unchanged.
5. The provider reads the command's answer and the call returns the result.

Each call ends in one of three ways:

- a result, which is `Completed` unless the command itself answered otherwise (`MaintenanceStatus.Busy` for a SQLite
  checkpoint a reader still needs);
- the exception of the gate, the open, the command or the cancellation, which propagate unchanged;
- `MaintenanceUnexpectedResponseException` when the database answers in a way the provider does not recognise. The
  library never guesses what such an answer means.

`result.ThrowIfNotComplete()` turns a result that is not `Completed` into `MaintenanceIncompleteException`. Every
command is reported to [diagnostics](diagnostics.md) as one `StatementKind.Maintenance` event naming its operation.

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
