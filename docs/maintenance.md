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
| Exclusive access | `AcquireExclusiveAsync` | in this process | in this process, and `pg_advisory_lock` against another process's acquisition |

## How every call runs

1. The request is validated. Every request may be null and has an optional `Timeout`; a `Timeout` of zero or less
   throws `ArgumentOutOfRangeException`.
2. An operation the provider does not support throws `CapabilityNotSupportedException` before any connection opens. A
   provider that does not implement `IMaintenanceProvider` is refused the same way. The capabilities are listed in
   [the capability matrix](providers.md#capability-matrix).
3. An operation that writes (checkpoint, VACUUM, ANALYZE, REINDEX) takes the writer gate exactly as an ordinary ORM
   write does: on SQLite it waits up to the busy timeout and throws the same exception when the gate stays taken; on
   PostgreSQL there is no gate. The integrity check only reads and takes no gate.
4. The command runs on its own connection from the Ops lane, outside any transaction, except for the SQLite
   table-scope `AnalyzeAsync` and `ReindexAsync`. The cancellation token goes to the gate, the open and the command.
   `Timeout` is the driver's `CommandTimeout`, in whole seconds rounded up; without it the driver's default applies. A
   SQLite table-scope `AnalyzeAsync` or `ReindexAsync` runs one guarded transaction on that one connection: it begins
   (taking the database's write reservation, so another connection's write waits until the call ends), checks that the
   table exists, runs the `ANALYZE` or `REINDEX` and commits. `Timeout` applies to the check and to the statement, so
   such a call can wait up to the connection's default timeout at the `BEGIN` (`OrmLiteOptions.CommandTimeoutSeconds`,
   never the request's `Timeout`), plus `Timeout` for the check, plus `Timeout` for the statement, plus (in
   rollback-journal mode, while a reader holds the file) the connection's default timeout at the `COMMIT`. A `COMMIT`
   that fails after the statement was reported leaves one completed event and the exception. The write reservation is
   held until the `COMMIT`, which follows the report of the call's event; a diagnostics sink must not block. Index
   scope, database scope and PostgreSQL run the one command alone, outside any transaction.
   The SQLite driver runs commands synchronously, so the built-in SQLite provider moves VACUUM, ANALYZE and REINDEX off
   the calling context before any connection opens or command runs: while another connection holds the database's
   write lock, such a call returns its task without waiting for the driver's busy wait. The task then completes or
   throws `SqliteException` unchanged, after the same timeout (the request's `Timeout`, else the driver's default). A
   table-scope `ANALYZE` or `REINDEX` instead waits for the write lock at its `BEGIN` for the connection's default
   timeout whatever the request's `Timeout` says, and the writer gate stays held for that wait. The writer gate, the
   cancellation checks and the diagnostic events keep their order. The same holds on an
   [exclusive scope](#exclusive-access). Checkpoint, the integrity check, PostgreSQL and a provider that is not the
   built-in one keep their scheduling, so a SQLite checkpoint called on its own is not covered; the checkpoint that
   VACUUM runs first is part of VACUUM and runs after the hop. The writer gate stays held across the hop, so a call that
   waits for a starved thread pool holds it for that long, and an ordinary write that waits for it meets the writer
   gate's own busy-timeout failure, which carries the same SQLite code as a lock held by another connection. The
   [runnable write maintenance case](../demo/MaintenanceDemo.cs) runs all three operations on both providers
   ([how to run it](../demo/README.md#run-all-three-writing-maintenance-operations)).
5. The provider reads the command's answer and the call returns the result.

Each call ends in one of three ways:

- a result, which is `Completed` unless the command itself answered otherwise (`MaintenanceStatus.Busy` for a SQLite
  checkpoint a reader still needs, `IssuesFound` for an integrity check);
- the exception of the gate, the open, the command or the cancellation, which propagate unchanged;
- `MaintenanceUnexpectedResponseException` when the database answers in a way the provider does not recognise. The
  library never guesses what such an answer means.

`result.ThrowIfNotComplete()` turns a result that is not `Completed` into `MaintenanceIncompleteException`. The
operation's own command is reported to [diagnostics](diagnostics.md) as one `StatementKind.Maintenance` event naming
its operation and covering the read of the answer. The SQLite table-scope check, its `BEGIN` and its `COMMIT` (see
[ANALYZE](#analyze)) are not reported, and a call that fails the check reports no event. A table-scope call refused at
its `BEGIN` (busy) or at the check reports no event at all, unlike index and database scope, where a
failure is one event carrying the error; a call that waits at the `BEGIN` reports nothing until it ends.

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
never changed. A table that does not exist fails with "no such table". On SQLite an index shares the table's namespace,
and `ANALYZE main.<name>` also accepts an index name, so the library first checks the database's catalog, in the same
write transaction as the `ANALYZE` (see [the numbered rules](#how-every-call-runs)): the name must be a table or a view
of the main schema (the match ignores ASCII case, as SQLite resolves names). A name that is only an index, an
eponymous virtual table such as `json_each` or `pragma_table_info`, or `sqlite_master` or `sqlite_schema` fails with
`SqliteException` "no such table: main.<name>" and nothing is analyzed. The check needs the target to exist, not to be
queryable: a view over an absent table, a virtual table whose module is not available and a table the connection may
not read are analyzed as `ANALYZE` alone analyzes them. Another connection cannot change the schema between the check
and the `ANALYZE`, because the call holds the write reservation across both. The check is not a diagnostics event, so a
call that fails it reports none. A view passes the check while `ANALYZE` does nothing for it.

A table name that holds a NUL character or half of a surrogate pair (a lone surrogate) is refused with an
`ArgumentException` before any statement is sent, on both providers, here and in [REINDEX](#reindex): the driver would
send a lone surrogate to SQLite as U+FFFD, so the request would analyze the table named with U+FFFD instead. The
refusal sits where the name is written, so it covers every statement that quotes a name; a name with a whole
surrogate pair (an emoji) is accepted. On PostgreSQL a table or index name over 63 bytes is refused the same way, with
`IdentifierTooLongException`, since the server would cut it and analyze or reindex another object that starts with the
same bytes; SQLite states no limit.

```csharp
await db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = NoteOrm.Descriptor });
```

The [runnable write maintenance case](../demo/MaintenanceDemo.cs) analyzes the notes table on both providers.

## REINDEX

`ReindexAsync` rebuilds the indexes of one table (`Table`), one index (`Index`), or the whole database when both are
null. Naming both throws `ArgumentException`. Table data is preserved. On SQLite a table-scope `REINDEX` makes the
same check as [ANALYZE](#analyze) in the same write transaction: a name that is not a table or a view of the main
schema, an index name included, fails with "no such table: main.<name>" before any `REINDEX` is sent (a plain missing
table now reads "no such table" instead of SQLite's "unable to identify the object to be reindexed"). Index scope and
database scope run the command alone, and a missing index fails with the database's own error; so does a table name
given as the `Index`, which rebuilds that table's indexes.

```csharp
await db.Maintenance.ReindexAsync(new ReindexRequest { Index = NoteOrm.Descriptor.Indexes[0] });
```

The [runnable write maintenance case](../demo/MaintenanceDemo.cs) rebuilds the notes table's indexes on both providers.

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

## Exclusive access

`AcquireExclusiveAsync` gives your code the database to itself for administrative work (a checkpoint, a VACUUM, a
REINDEX that must not run next to other users) and ends when you dispose the scope it returns.

```csharp
await using var scope = await db.Maintenance.AcquireExclusiveAsync(
    new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(30) }, ct);
await scope.Maintenance.CheckpointAsync();
await scope.Maintenance.VacuumAsync();
```

The call waits until every connection the library has leased on that database has been given back. The barrier starts
where the database's gate is raised, which on PostgreSQL is after the engine's cross-process lock has been granted (the
call first waits for another process's scope, and until it has the lock your own callers are not held back). From then
on every caller that comes after the barrier waits too: an ORM read, a write, a unit of work, a stream, a migration run
or a maintenance call, from any flow and from any `OrmContext` on the same database in this process, whatever lane it
uses. They wait, with no connection held, until the scope is disposed or their own token is cancelled; nothing is
refused, nothing is bounded and nothing is returned as busy. A database that is not this one is not affected, and
neither is a context that never acquires. When the scope is granted it holds its own connection, and on PostgreSQL the
session lock described below.

The drain waits for every connection in use, for as long as it lives: an open streamed reader, a connection you never
disposed and a lease held for a long time (an `AdvisorySessionLocks` lease, for one) keep the acquisition waiting until
it ends or your `Timeout` or token does.

| | Excluded while the scope is held | Not excluded |
| --- | --- | --- |
| Same process | every ORM caller of the same database, on any context and lane | a connection opened outside the library (a driver connection you made yourself) |
| Other processes | PostgreSQL: another process's `AcquireExclusiveAsync` on the same database | ordinary queries of other processes, other SQLite processes, direct clients, and the migration runner's own lock |

The library cannot promise more than that. A client that does not take part in the mechanism, in this process or in
another, is not held back, and on SQLite another process can still make a checkpoint answer `Busy` because it holds a
reader.

### What `Timeout` and the token cover

`Timeout` and the token are one deadline over the whole acquisition: the wait for another acquirer, the scope's
connection, PostgreSQL's lock and the drain of the connections in use. A `Timeout` must be positive and at most about 49
days (`uint.MaxValue - 1` milliseconds, what a cancellation timer accepts); null waits until the token is cancelled. When `Timeout` passes first the call throws
`TimeoutException` (its message names the timeout and nothing about the connection); when the token is cancelled it
throws `OperationCanceledException`; when both have fired the token's exception wins; any other failure is thrown as it
is. On every failure everything the call took is given back, so a failed or cancelled acquisition leaves nothing
behind: the engine's release command is sent whenever the lock command was started (a wait that was cancelled can still
be granted by the server), it runs under a limit of its own of the `Timeout` or five seconds, whichever is shorter, and
a failure of that clean-up never replaces the exception you get. `Timeout` never bounds how long you hold the scope, and
disposal never uses the token.

Always pass a `Timeout` or a token. A flow that already holds a connection and opens a second one while an acquisition
is pending waits at the raised gate for the acquirer, while the acquirer waits for the first connection, and nothing
ends that wait but the acquirer's `Timeout` or token (or the nested caller's own token). The library has no per-flow
mark that would let a nested flow through. It happens in code you may not think of as nested:

- acquiring inside your own open `UnitOfWork` or stream, or acquiring twice in one flow;
- a migration run, which holds one connection for its lock and opens more for its units;
- a read on the same context inside an open `UnitOfWork` or stream;
- a write of the library's own on the same context inside an open `UnitOfWork` that does not run on the unit's own
  connection (`OrmExec.InsertAsync`, an entity or query write, `InsertMany`, `Maintenance.AnalyzeAsync`), which waits
  at the raised gate like any other caller; a write bound to the unit, as with `On(unit)`, does not wait there;
- a relation-loading or graph read that opens a second connection while the first is in use.

Do not acquire while the same flow holds a connection, and treat a `Timeout` of null as "wait for ever".

### Exclusive access and the admission queue

The ticket of a caller that waits in the [admission queue](configuration.md#admission-queue) is taken before it waits,
so the drain counts it: the acquisition waits for every caller that was running or queued when the gate was raised, in
arrival order, and the scope is granted after the last of them. Callers that arrive after the gate was raised wait at the
gate and take no place in the queue. The latency of the acquisition therefore grows with the queue depth at that moment,
bounded only by the `Timeout` or token you pass. A caller that cancels while it is queued gives its ticket back, so the
drain does not wait for it, and cancelling the acquisition lowers the gate and leaves the queue as it was. The scope's
own connection and the maintenance calls inside it are never queued, so a full queue cannot stall them. A scope that is
never disposed keeps the gate raised, so every caller behind it waits for ever (its own connection takes no place in the
queue, and no lease timeout ends it): pass a `Timeout` to every `AcquireExclusiveAsync` and always dispose the scope.

### Inside the scope

Run maintenance through `scope.Maintenance`. It is the same five commands of this page, run one at a time on the scope's
own connection, and it enters neither the database gate nor the writer gate. Any other call on that database, including
one from the holder's own flow, waits like everyone else's until the scope is disposed. After disposal
`scope.Maintenance` throws `ObjectDisposedException`. The scope's connection is opened with the ambient
`System.Transactions` transaction suppressed, so its session (the PostgreSQL advisory lock, a checkpoint, `VACUUM`) is
outside any ambient transaction, whichever the provider.

The scope runs its calls one at a time: a call made while another is running waits for it, with no connection held and
no command sent, and then runs; its own token cancels that wait and leaves the scope as it was. `DisposeAsync` waits for
the running call before it sends the exit command and disposes the connection (to hurry a call, give it a `Timeout` or
cancel its token; a call with neither that is stuck on the server keeps the scope, and the database, held until it
returns). A call made after the disposal began, or still waiting for its turn when it began, throws
`ObjectDisposedException` and sends nothing; a waiting call throws it once the running call has ended. You can
therefore start calls without awaiting each one first; await them before you rely on their answers.

Two limits belong to the calls themselves. A call that does not leave the calling context before its command (the
checkpoint, the integrity check and every PostgreSQL operation; VACUUM, ANALYZE and REINDEX on SQLite do leave it) gives
the scope's turn back where the caller's context runs the continuation, so await scope calls from a context that does:
a caller whose context is never run keeps the next call and the disposal waiting. And the scope's turn is held while the
call's diagnostics event is reported (and while the exit command's event is reported at disposal), so a diagnostics sink
that waits for another call on the same scope, or for its disposal, waits for itself.

The scope takes no writer gate on purpose. The library takes the SQLite writer gate and a connection in both orders: a
unit of work leases a connection and then takes the writer gate, while a write or a maintenance call takes the writer
gate and then leases a connection. A scope that held the writer gate while it waited for connections to finish would
stall every unit of work that began after the acquisition started until the writer gate's busy timeout threw a
`SqliteException` into it, which breaks "active operations can finish"; one that took it after the drain would wait for
an ordinary write that holds the gate while it is blocked at the raised database gate. The database gate already
excludes every in-process caller, and the writer gate only ever did that, so nothing is lost.

### Code that takes the SQLite writer gate itself

Both orders are safe because of one rule: a flow that holds a database's writer gate is let through that database's
raised gate until the scope is granted, so the units of work that wait for the writer gate can finish and the drain can
end. A write the library itself starts after the acquisition began waits for the scope first, holding nothing, and only
then queues for the writer gate. After the grant a writer-gate holder waits at the gate like everyone else (it holds
the writer gate while it waits, and nothing waits on that gate). If your own code calls `ISqlProvider.EnterWriteAsync`,
take a connection first, or open the connection in the same method that awaited the writer gate: the pass belongs to
the flow that took the writer gate, so a lease handed to another flow, or taken inside an `async` helper that returns
before the connection opens, does not carry it and that flow waits at the raised gate while it holds the writer gate
(until your `Timeout` or token ends the acquisition).

### Ending the scope

`DisposeAsync` first waits for the call that is running on the scope, if any, then runs the engine's release command (on
PostgreSQL, a failure on a session that is already gone is ignored), disposes the scope's connection (on PostgreSQL that
ends the scope's own session), lets the waiting callers in, and frees the slot for the next acquirer, each step even if
the one before it failed. It is safe to call twice. A scope that is never disposed holds the database in this process
until the process ends; there is no finalizer to rescue it.

### The engines

- **SQLite.** The scope is in-process only. Two spellings of one file share a gate (the key is the canonical name of the
  first name seen for the file, as the writer gate's is); a database that cannot be named, such as a private in-memory
  one, gets a gate of its own that excludes no other data source. A second name that the host can tell is the same file,
  a hard link, takes the gate and so the admission slot of the first name seen for it (ORML-446): verified in CI on
  Linux, implemented from the platform documentation and not exercised in CI on Windows and macOS. Linux needs glibc
  2.28 or later and a kernel 4.11 or later. On musl (Alpine) and Bionic, on BSD, on an older glibc or kernel, on a
  big-endian CPU and on any other host a hard-linked name still has its own gate and its own admission slot (see [SQLite
  concurrency](providers.md#sqlite-concurrency)). Another process is not held back.
- **PostgreSQL.** The scope's session takes `pg_advisory_lock(5715715867062846284)` (the key is `0x4F524D4C4558434C`,
  the text `ORMLEXCL`) and releases it with `pg_advisory_unlock` on disposal; advisory locks are per database. The
  scope's session is its own: it is opened outside the context's connection pools, so closing it ends the session and with
  it the lock, even when the release command failed or was cut short. A session that is lost during a hold (the backend
  is terminated, the network drops) silently ends the cross-process lock while in-process exclusion goes on; the scope
  does not detect it. The lock command waits for as long as another session holds the lock, bounded only by your `Timeout` and token. That key is
  reserved: do not use it with `AdvisorySessionLocks`. The in-process gate is keyed by host, port and database name
  (the host compared case-insensitively; the user name when no database is given), so two contexts that spell one server
  differently (an alias, a pooler) do not share a gate in this process; they still meet at the advisory lock. The host
  is lower-cased even when it is a Unix-socket directory, whose path is case-sensitive, so `/Var/Run/Postgresql` and
  `/var/run/postgresql` share one gate (more waiting than needed, never a missed exclusion). A
  connection string that gives a host but neither Username nor Database has one fixed key for that host and port, so
  two contexts built from it share a gate; the library does not read PGUSER or the operating-system user, so such a
  string and one that names the same user or database explicitly are two gates. A connection string with no host, or
  that does not parse, gets a gate of its own. A connection string that lists several hosts, with or without
  `Load Balance Hosts`, is keyed by the text of the list, while the advisory lock is held on one server only, so the
  library does not promise exclusion against other processes for it.
- **Both.** The enter and exit commands are reported to [diagnostics](diagnostics.md) like any maintenance command, as
  `MaintenanceOperation.Exclusive`; SQLite sends none.

### Refusals

Before anything opens: a call on the `Maintenance` of a scope that has been disposed throws `ObjectDisposedException`; a
`Timeout` of zero or less, or above the maximum, throws `ArgumentOutOfRangeException` (its `ParamName` is `Timeout`); a
provider that does not
implement `IMaintenanceProvider` or declares `Capability.ExclusiveMaintenance` as `None` throws
`CapabilityNotSupportedException`; a context whose data source is not the one `OrmLite.OpenAsync` composes throws
`InvalidOperationException` (a plain data source cannot take part in the gate, so exclusion could not be promised); and
a token that is already cancelled throws `OperationCanceledException`. That is the order they are checked in.

As with the other calls (see [How every call runs](#how-every-call-runs)), the steps of this one that do not wait (the
validation, taking the acquirer slot when it is free, opening the scope's connection) run on the calling thread before the
task is returned.
