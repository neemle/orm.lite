# Provider capabilities and limits

[Documentation](README.md)

## Capabilities per provider

Every provider declares, for each capability, `Native` (the database does it), `Emulated` (the provider does it with
the same or stronger meaning) or `None`. A declaration or call that needs a capability the provider does not have is
refused by name before any statement runs, and at build time when the project's providers are known (`ORMLITE015`,
`ORMLITE016`). This table is the content of the two manifests the packages ship
(`src/Postgres/assets/ormlite.capabilities.postgres.txt` and
`src/Sqlite/assets/ormlite.capabilities.sqlite.txt`), which a test compares with the providers'
declarations; at run time `db.Provider.Capabilities.Manifest()` prints the active provider's.

### Declare the capabilities of a provider you write

A provider you implement (`ISqlProvider.Capabilities`) states the level of every capability with `CapabilitySet.Declare`, one
`(Capability, Support)` pair each. There is no default level and no way to start from "everything": a call that leaves a
capability out is an `ArgumentException` that names every capability it left out (in the order of the enum), and a capability
stated twice, an undefined `Capability` and an undefined `Support` are refused the same way, so a capability that a later
version of the library adds is a construction error for your provider until it states what it supports, and is never a level
it inherits without a word. `With` and `WithMaxIdentifierBytes` still change a declared set.

```csharp
public CapabilitySet Capabilities { get; } = CapabilitySet.Declare(
    (Capability.PartialIndex, Support.Native),
    (Capability.AlterConstraint, Support.Native),
    // ... one line for each capability of the Capability enum, ending with:
    (Capability.OnlineIndex, Support.Native));
```

Do not build the list from `Enum.GetValues<Capability>()`: that restores the silent default the declaration removes. Before
this release the same set was written `CapabilitySet.Everything().With(Capability.Upsert, Support.None)` (every capability
`Native`, then the exceptions); `Everything()` and `Nothing()` are gone, see the [changelog](../CHANGELOG.md).

### Identifier length

A manifest also states `MaxIdentifierBytes` when the provider keeps only so many bytes of a name. PostgreSQL keeps 63
and cuts a longer name without a word, so two long names could become one and `CREATE INDEX IF NOT EXISTS` would skip
the second. A migration that creates a table, column, constraint, index, view or sequence with a longer name (counted in UTF-8
bytes) is refused by name with `IdentifierTooLongException`, and the generator reports an entity's table, view, column,
index or join table name over the limit as `ORMLITE034`. SQLite states no limit.

### Capability matrix

| Capability | What it covers | PostgreSQL | SQLite |
| --- | --- | --- | --- |
| `Upsert` | insert or update on a key conflict | Native | Native |
| `Returning` | read back the written row | Native | Native |
| `PartialIndex` | the unique-while-live index (`[Index(LiveOnly = true)]`), an `[Index]` filter, and the `IndexCondition` filter of `MigrationBuilder.CreateIndex` and `CreateUniqueIndex` | Native | Native |
| `IndexNullsOrdering` | `nulls first` or `nulls last` in an `[Index]` term | Native | None, refused by name |
| `IndexCollation` | `collate` in an `[Index]` term | Native | Native (BINARY, NOCASE, RTRIM) |
| `IndexExpression` | `lower(column)` in an `[Index]` term | Native | Native |
| `AggregateFilter` | counting a filtered subset, also per group (`AggregateCountWhere`, `Grouping.CountWhere`) | Native | Native |
| `NullSafeEquality` | equality that treats two nulls as equal | Native | Native |
| `ArrayParameter` | a list bound as one parameter (`Contains`, `IN`) | Native | Emulated |
| `RowLock`, `KeyPreservingRowLock` | row locks inside a unit of work | Native | Emulated |
| `RowLockWait` | `ForUpdate(LockWait.NoWait)` and `ForUpdate(LockWait.SkipLocked)` (`NOWAIT`, `SKIP LOCKED`) | Native | None, refused by name |
| `CommonTableExpression` | `AsCte`, `db.Query(cte)`, `WhereIn(column, cte)` and the hierarchy reads (`AncestorsAsync`, `DescendantsAsync`) | Native | Native |
| `NamedLock` | named exclusive and shared locks | Native | Emulated |
| `IntervalArithmetic` | adding an interval to a time | Native | Emulated |
| `AlterConstraint` | add or drop a named constraint (`AddForeignKey`, `AddForeignKeyWithActions`, `AddCompositeForeignKey`, `AddUniqueConstraint`, `AddCheckConstraint`, `DropForeignKey`, `DropForeignKeyGuarded`, `DropConstraint`, `DropCheckConstraint`) or convert a foreign key's action ([conditional constraints](migrations.md#conditional-constraints-add-if-absent-drop-if-present)) | Native | Emulated (a table rebuild; only constraints written with a name are found by name) |
| `ObjectMarker` | markers the library keeps on tables, indexes and views (`CreateView`, `ReplaceView`, `CreateViews`, `[View]`); `DropView` and `DropViews` ask for no capability themselves (on SQLite the planner removes the marker of the dropped view when there is one, on PostgreSQL the drop is a plain `DROP VIEW`) | Native | Emulated |
| `CatalogGuard` | `IF NOT EXISTS` style guards on schema changes, and the guarded `AddForeignKeyWithActions(..., ifNotExists: true)`, `AddCompositeForeignKey(..., ifNotExists: true)`, `AddUniqueConstraint(..., ifNotExists: true)` and `AddCheckConstraint(..., ifNotExists: true)`, decided by `ISchemaCatalog.ConstraintAsync` | Native | Emulated |
| `SessionLock` | a lease held for a whole session | Native | None |
| `JsonDocument` | `Jsonb` properties, the hidden column of a `CustomFields` property and `SetCustomField` / `RemoveCustomField` ([custom fields](entities.md#custom-fields)), and the `Db.Json*` markers; a JSON member read in a name-based predicate (`ColumnValue.JsonKeyValue`) | Native | Emulated |
| `ExactDecimal` | exact `decimal` columns (`[Numeric(p, s)]`): compare, order, index, sum; a decimal literal in a name-based predicate (`ColumnValue.Decimal`) | Native | Emulated |
| `Checkpoint` | `Maintenance.CheckpointAsync` ([maintenance](maintenance.md#checkpoint)) | None, refused by name | Native |
| `Vacuum` | `Maintenance.VacuumAsync` ([maintenance](maintenance.md#vacuum)) | Native | Native (checkpoint, then VACUUM) |
| `Analyze` | `Maintenance.AnalyzeAsync` of the database or one table ([maintenance](maintenance.md#analyze)) | Native | Native |
| `Reindex` | `Maintenance.ReindexAsync` of the database, a table or an index ([maintenance](maintenance.md#reindex)) | Native | Native |
| `IntegrityCheck` | `Maintenance.CheckIntegrityAsync` ([maintenance](maintenance.md#integrity-check)) | None, refused by name (use `amcheck`) | Native |
| `TransactionIsolation` | `UnitOfWork.BeginAsync(context, level)`; the levels each engine runs as themselves | Native (ReadCommitted, RepeatableRead, Serializable) | Native (Serializable) |
| `MigrationTimeouts` | `MigrationBuilder.LockTimeout` and `StatementTimeout` ([migrations](migrations.md#limit-how-long-a-migration-waits-or-runs)): the limits of one migration's unit | Native (`lock_timeout` and `statement_timeout` for the unit's transaction, plus the command timeout) | Emulated (the connection's wait for the write lock, and the command timeout, which bounds waits and never interrupts a running statement) |
| `MaterializedView` | `[View(name, Materialized = true)]`: `CREATE MATERIALIZED VIEW` in a migration and `RefreshMaterializedViewAsync`; the build names it (ORMLITE016) for a `CreateView`, `ReplaceView`, `CreateViews` or `DropViews` call whose definition is written with `Materialized = true` or built with `Query.AsView` of a `[View(Materialized = true)]` type | Native | None, refused by name |
| `Sequence` | `MigrationBuilder.CreateSequence` and `DropSequence` (migrations), `NextValueAsync` and `NextValuesAsync` | Native | Emulated (a row of the library's table `orm_sequences`) |
| `ObjectComment` | `MigrationBuilder.SetTableComment` and `SetColumnComment` and their read-back (`ISchemaCatalog.TableCommentAsync`, `ColumnCommentAsync`) ([migrations](migrations.md#table-and-column-comments)) | Native | None, refused by name |
| `StoredFunction` | `DropFunction`: a function that takes no argument, by name | Native | None, refused by name |
| `TypedJsonKeyIndex` | `IndexTerm.JsonKeyOf` with a Number or Boolean order: an index over a JSON key read as a number or a flag; `IndexTerm.CustomFieldOf<DateTimeOffset>`: an index over a custom field read as an instant | None, refused by name: the typed JSON-key read is not an immutable expression on PostgreSQL (see [migrations](migrations.md#index-a-json-key-or-search-inside-a-document)) | Emulated (the library's connection functions) |
| `InvertedIndex` | `IndexMethod.Inverted(...)`: a GIN index for JSON containment or trigram text (trigram needs the pg_trgm extension) | Native | None, refused by name |
| `AlterColumn` | `MigrationBuilder.AlterColumn` ([migrations](migrations.md#change-a-column)): the type, default and nullability of one column in one operation, limited to the conversions both providers store alike | Native (one `ALTER TABLE`) | Emulated (a rebuild of the table; the stored text of the one column is edited; a key or generated column is refused) |
| `ExclusiveMaintenance` | `Maintenance.AcquireExclusiveAsync` ([maintenance](maintenance.md#exclusive-access)): exclusive access to the database for administrative work | Native (the in-process gate, and an advisory lock on a reserved key against another process's acquisition) | Native (the in-process gate only) |
| `GeneratedUuid` | `ColumnValue.NewUuid()`: a new random uuid, as canonical lower-case text, for every row an insert from a select produces ([insert rows from a select](migrations.md#insert-rows-from-a-select)) | Native (`gen_random_uuid()`) | Emulated (a version-4 text built from the core functions `randomblob`, `hex`, `substr` and `random`; no registered function) |
| `OnlineIndex` | `CreateIndex` with `Concurrently` set: an index built without blocking writes to its table | Native | None, refused by name |

On SQLite a sequence is a row of the library's table `orm_sequences`, made by the first `CreateSequence`; `NextValueAsync` and `NextValuesAsync` advance the row with one guarded `UPDATE`. A draw made on a unit of work is part of its transaction, so a rollback undoes it and the value is issued again; a draw made on the context commits by itself. No typed migration operation creates, changes or writes a table of that name.

A guarded `AddForeignKeyWithActions(..., ifNotExists: true)` or `AddCompositeForeignKey(..., ifNotExists: true)` and the two drops with `ifExists` ([conditional constraints](migrations.md#conditional-constraints-add-if-absent-drop-if-present)) add no capability: they ask for `AlterConstraint` and, for the guarded add, `CatalogGuard`, which both providers hold, and a provider that holds either as `None` refuses the operation by name before any statement. Both providers decide the guard with `ISchemaCatalog.ConstraintAsync`, which finds the constraints of a table by name: every kind PostgreSQL lists (primary key, foreign key, unique, check, exclusion, constraint trigger) and, on SQLite, those written with a name at the table level or inline on a column.

### Migration timeouts

`MigrationTimeouts` is the one capability behind `MigrationBuilder.LockTimeout` and `StatementTimeout`. A provider that
states it `None` is refused a migration that declares either, by name, before the unit runs. A provider that states a
level implements `ISqlProvider.BeginMigrationUnitAsync`, which begins the unit's transaction with the limits in force and
returns what puts back anything it changed on the connection; the interface's default refuses by name, so a provider that
wraps another and does not forward the member (`BindLimitProvider` in the tests does) refuses a declaring migration
instead of running it unbounded. That refusal comes when the unit begins, so migrations before it in the same run have
been applied; a provider that states `None` is refused before any unit. SQLite's
level is `Emulated` for two reasons stated plainly: it has no per-transaction lock timeout, so the unit's wait is the
connection's own for the unit's length (whole seconds, rounded up), and the driver's command timeout, which is also the
statement timeout, bounds a statement's wait for a busy database or a locked table and does not interrupt a statement that
is running.

### Exclusive maintenance

`ExclusiveMaintenance` is the capability behind `OrmMaintenance.AcquireExclusiveAsync`. A provider that states it `None`,
or does not implement `IMaintenanceProvider`, is refused by name before any connection opens. A provider that states a level
takes part through default members, so a provider written before them keeps compiling and gets an in-process scope:

- `ISqlProvider.DatabaseKeyOf(DbDataSource)` names the database a lane's data source reaches, or returns null (the
  default). Every `GatedDataSource` of one key shares one gate, so the scope holds back all of them; a null key makes the
  gate private to that data source. The key is a dictionary key in this process; do not rely on it staying out of text: the
  busy error of the SQLite single-writer gate names the database file (the canonical path of the first name seen for
  it), while the shard slots mask it in their own messages. SQLite names the canonical name of the first name seen for
  the file; PostgreSQL names the host (with its length), port and database,
  so that no host can run into the port or the database name. A gate lives while a data source, a connection, an exclusive
  scope or a waiter uses its database; an idle database's gate is reclaimed by the garbage collector and made again on the
  next use. A reclaimed gate leaves a small entry (the key and a dead reference) that an automatic sweep removes, and the
  sweep runs when the entries held reach twice the entries that stayed after the previous sweep (never fewer than 256), so
  after a peak of P databases up to about P such entries can stay until about P more distinct databases are opened: the
  entries held are bounded by about twice the largest number of databases in use at once since the last sweep, not by the
  number ever opened, and the memory of a reclaimed gate is released when the garbage collector runs (the registry holds
  gates by weak reference). The SQLite single-writer gate follows the same rule.
- `IMaintenanceProvider.RenderExclusiveEnter()` is the command that takes the engine's cross-process lock on the scope's
  own connection, waiting while another session holds it (PostgreSQL: `pg_advisory_lock` on a reserved key), or null
  (the default, and SQLite).
- `IMaintenanceProvider.RenderExclusiveExit()` releases it. A provider that renders an enter command renders the exit.
- The PostgreSQL `DatabaseKeyOf` names the database, else the user name; a connection string with a host but neither
  Username nor Database gets one fixed key per host and port (the driver takes both from the process, and the library
  does not read the environment), so every data source of one such string shares a gate. It is a different key from a
  string that names the same user or database, and a string with no host, or one that does not parse, still gets a
  private gate. Such a string now holds one entry per host and port in the gate registry, where it used to get a private
  gate that the collector reclaimed; reclaiming registry entries is a separate item (ORML-445).
- `IProviderFactory.CreateExclusiveDataSource(OrmLiteOptions)` (on the factory, not the provider) returns a data source
  whose connections end their session when they are closed, or null (the default, and SQLite: the scope then uses the Ops
  lane). A provider whose scope holds session state that must not outlive the scope returns one: PostgreSQL returns its
  connection string with the pool switched off, so that closing the scope's connection ends the session and its
  advisory lock whatever the enter and exit commands did.

A provider that wraps another must forward the three provider members, or the wrapped provider's scope degrades to
in-process only.

### Admission queue

Every connection the library leases first takes a place in a queue in front of its pool (see
[Admission queue](configuration.md#admission-queue)); the provider states how many places a pool has. Two default members
of `IProviderFactory` carry that, so a factory written before them keeps compiling and its pools are not limited:

- `IProviderFactory.DefaultMaxActive(DbDataSource source)` returns the number of connections of the pool behind `source`
  that the library may hold at once, or null for no limit (the default). It is read once per lane when the context opens
  and must be a pure function of the source: the same source always gives the same answer, with no state and no I/O,
  because every context handed that source shares one queue and the first limit given for it is the one kept. A value
  below 1 is refused when the context opens. SQLite answers 1. PostgreSQL answers the `Maximum Pool Size` of the
  connection string the data source keeps (100, the driver's default, when it names none), null when `Pooling` is off, and
  null for a string that cannot be read; it never throws.
  Only `OrmLite.OpenAsync` reads it: a `GatedDataSource` built by hand has no admission plan and is not limited.
- `IProviderFactory.AdmissionPerDatabase` says that the limit is one for the whole database, not one per data source: a
  SQLite file is one resource whatever the lane or the context that reaches it, so every `GatedDataSource` of one
  database key shares one queue. The default is false: a pool is the data source, so lanes and contexts handed the same
  source instance share one queue, and two sources of one database are two pools with a queue each. The queue lives on
  the database's gate, so it follows the gate: a provider that reports no database key has a queue of its own for each
  context. The names of one SQLite file that the host can tell are one file (a hard link, where the file id is read;
  see [SQLite concurrency](#sqlite-concurrency)) share one queue, as they share one gate.

### Grouped query behavior

Grouping (`Query<T>.GroupBy`, `Having`, `AggregateMax`, `AggregateAvg`) needs no capability beyond `AggregateFilter` for
`CountWhere`: both databases run `GROUP BY`, `HAVING` and the aggregate functions natively. The result types are what
differ. An average of a number column is cast to a `double` on both (`numeric` on PostgreSQL, `REAL` on SQLite); over a
decimal column `Avg` is refused, and `AvgDecimal(column, scale)` gives an exact `decimal` rounded half away from zero to the
scale you name. Sum, min and max of a decimal column are exact on both providers (`ExactDecimal`), also in `Having` and in
an ordering. The sum and the average have no range limit: on SQLite they add the digits exactly, past `decimal.MaxValue`
and at any scale, and the text of a SQLite sum keeps the largest scale written (`1.10` plus `2.20` is `3.30`). A sum
that a C# `decimal` cannot hold exactly is still ordered, compared and cast to text exactly in SQL. A typed read of it
into a `decimal` or `decimal?` is refused, never rounded, whether it is past `decimal.MaxValue` or within that range
with more digits than a `decimal` keeps (`799999999999999999999999999.92`): `AggregatesAsync`, a grouped `Sum<decimal>`
and a grouped `AvgDecimal` throw an `OverflowException` on both providers. `ScalarAsync<decimal>` over such a total
throws an `OverflowException` on PostgreSQL and an `InvalidCastException` on SQLite. Read it as text: `Sum<string>` on
SQLite, or `CAST` it to text in SQL. On PostgreSQL an `AvgDecimal` at scale 2 of about `7.9e26` or more with a decimal part
throws an `OverflowException` too, although a `decimal` holds it. A PostgreSQL sum over a column of scale 5 or more is
wrapped in `trim_scale(...)` and comes without its trailing zeros, because Npgsql 10.0.3 does not read some large sums
with them. Over a column of scale 1 to 4 (4 is the scale of a `decimal` property with no `[Numeric]`) there is no
such wrapper, and two typed reads still fail on PostgreSQL. A sum with a decimal part of about `7.9e(28 - scale)` or
more (`7.9e27` at scale 1, `7.9e24` at scale 4) throws an `OverflowException`; at scales 2 to 4 that includes sums
that a `decimal` holds and SQLite reads (`8000000000000000000000000.5` over a `numeric(28,4)` column). A sum that is a
whole number of `1e28` or more can throw an `IndexOutOfRangeException` (`10000000000000000000000000001`).
One read still rounds on SQLite with no error: a row mapper reads a decimal column with the driver's `GetDecimal`, so a
view row with a decimal `Sum` column gets `799999999999999999999999999.9` for the total above.
Every grouped ordering term is `NULLS LAST`. The values of `Having` and the filters of `CountWhere` bind
into `BoundParameters` of the query the grouping came from, which is one list for every statement that query and its
groupings render, so a `Where` added afterwards takes the next slot. `AsView` is the opposite: it gives back the aliases
and values its columns allocate, so defining a view twice from one query gives two equal definitions.

## Limitations, stated plainly

### Decimals and JSON documents

- A `decimal` is exact on both providers: `numeric(p, s)` on PostgreSQL, and on SQLite decimal text under an exact
  collation with a fit check (`ExactDecimal` is `Emulated`). A decimal wider than 28 digits is refused by name on
  SQLite, and a decimal read back keeps the scale it was written with on SQLite, where PostgreSQL returns the
  declared scale; the values are equal and only their text differs.
- JSON documents are `Emulated` on SQLite (see [JSON on SQLite](#json-on-sqlite)) and differ from PostgreSQL in the
  ways listed there.
### SQLite concurrency

- SQLite is one writer at a time. Writes and units of work take a gate keyed by the database file; a second writer
  waits for it and fails
  with an error once the busy timeout passes (30 seconds unless `BusyTimeoutSeconds` says otherwise), instead of
  waiting forever. That holds for a write that has no connection yet (every standalone write takes the gate before it
  leases one). A unit of work leases its connection first, and with the default of one connection per database it waits
  for that connection in the [admission queue](configuration.md#admission-queue), never refused, until the unit that
  holds the file ends. The gate is keyed by the file the engine opens, so two spellings of one file share it: a relative
  and an absolute path, a symlink and its target, `|DataDirectory|` and the directory it stands for, a `file:` URI and
  its path, and, on a case-insensitive volume, names that differ only in case. The path is fixed when the data source
  is created: a relative name, a `|DataDirectory|` name and a relative `file:` URI are made absolute then, so a later
  change of working directory cannot move an open database; the key itself is computed once, at the first use of the
  data source, and kept. The key is the canonical name of the first name seen for the file: two names that are not
  spelled alike but reach one existing file are recognised as one by the file's identity, read at that first use, and
  the later name takes the key of the first, so `DatabaseKeyOf` and the name in the busy error depend on which name the
  process used first. On Linux with glibc 2.28 or later (the first with the `statx` wrapper) and a kernel 4.11 or later,
  a hard link and a bind mount of one file share the gate of the first name seen: hard links are verified in CI, bind
  mounts could not be tested there. On Windows and macOS the same is implemented from the platform documentation, not
  exercised in CI on this platform. Where the identity is not read (musl (Alpine) and Bionic, BSD, a glibc before 2.28,
  a kernel before 4.11, a big-endian CPU and any other operating system) and wherever it cannot be read (a filter that
  refuses the call, a read that fails), the key stays the canonical path and a hard-linked name has a gate of its own,
  as before. The cost of the read is paid at every first use of a data source. One read is one metadata call that opens
  no file on Linux (`statx`) and on macOS (`getattrlist`), and on Windows is a zero-access open of the file, one query
  and a close. A first use on a file that does not exist makes one read. A first use on a file that exists reads the
  name, then each name still waiting for its file (at most 256) and, for a waiting name whose file now has a first name,
  that first name again, then the first name of the file when it is another name: at most 2 x 256 + 2 = 514 reads, 4 for
  one waiting name and 8 for three. The call that registers the 256th file also sweeps and reads every registered first
  name once (257 reads there when no name is waiting, more when waiting names resolve in the same call), and the next sweep comes when the registry holds twice what is left, and never before 256 entries. There is no cache of a name's answer:
  each data source asks again at its first use; the registry keeps one entry for each distinct file used in the process,
  a sweep removes an entry whose name no longer reaches its file, and it has no other cap. Whether a network share, a
  Windows short or UNC name or a Unicode normalisation variant of one file is grouped is the answer of the file identity
  and not a promise: none of it is tested in CI; a manual run on macOS (APFS) gave one id for the two normalisations of
  one name, on Linux two names that are different directory entries stay different files, and on Windows a short or UNC
  name of one local file would reach one file id through the implemented probe, which is not verified. Residuals: R1 two
  names that were both used before their file existed are not joined for those data sources (only for data sources first
  used later); R2 when the first name's file is replaced by another file while an alias still reaches the old one, the
  data sources already keyed keep the first name and a data source first used on the alias gets the alias, so two data
  sources of one name can hold two keys; R3 at most 256 names wait for their file, the oldest is dropped when more wait
  and then behaves as R1; R4 the file can change between two reads; R5 an inode number is not unique among live files on
  some network and exotic file systems, which can join two files and costs a wait, never data; R6 a read that fails (a
  descriptor limit, an I/O error, a changed permission) counts as no identity for that call: a name whose own read fails
  keeps its path key, and a first name whose read fails when a later name asks is taken as replaced, so that later name
  keys itself and the data sources keyed on each side hold two keys for one file, as before this change and never a loss
  of data.

  Not verified (ORML-446): any run on Windows; whether the macOS file id is shared by hard links on every volume format
  (APFS, HFS+) and on a network volume (a manual run on APFS gave one id for a file and its hard link, not a CI result);
  a zero-access open on Windows against the share modes of other handles; Windows long paths, where the read may fail and
  the key then stays the path; inode behaviour on any file system but the one CI mounts; bind mounts; musl, Bionic and BSD; a
  glibc before 2.28, a kernel before 4.11, a filter that refuses `statx` and a big-endian CPU.

  The minimum engine version is checked when a connection opens.
- Connections to one file are admitted one at a time: the default limit is one connection per database, for the Request
  and Background lanes and every context together, and callers wait in arrival order for it (see
  [Admission queue](configuration.md#admission-queue)). A flow that holds a connection and asks for a second one waits
  for its own token, so inside a unit of work or a stream use the connection you hold.
- Several processes may write one SQLite file only through that busy timeout.
- SQLite's driver runs commands synchronously, so while another connection holds the database's write lock a writing
  call (a write, a unit of work or a maintenance call that writes) can block the calling thread for up to its command
  timeout before its task is returned, then completes or throws `SqliteException` unchanged. The one exception is the
  built-in provider's VACUUM, ANALYZE and REINDEX, which leave the calling context before any I/O and return their task
  without waiting (the exclusive scope's calls too; see [Maintenance](maintenance.md)); a SQLite checkpoint called on
  its own and the integrity check keep the synchronous call. The timeout is a maintenance request's `Timeout` when it has one, else the
  driver's default: the busy timeout above, unless the connection string sets `Default Timeout` itself. The
  [runnable write maintenance case](../demo/MaintenanceDemo.cs) runs the three operations
  ([how to run it](../demo/README.md#run-all-three-writing-maintenance-operations)).

### Constraint violations

`ConstraintViolationException` ([entities](entities.md#constraint-violations)) is built from each driver's documented
error contract, never from message text, so what it can say differs by provider:

| Kind | PostgreSQL (`SqlState`) | SQLite (extended result code) |
| --- | --- | --- |
| `Unique` | `23505` | `2067` (unique), `1555` (primary key), `2579` (rowid) |
| `ForeignKey` | `23503`, `23001` (a parent delete or update that an `ON DELETE`/`ON UPDATE RESTRICT` key blocks) | `787` |
| `Check` | `23514` | `275` |
| `NotNull` | `23502` | `1299` |

| Field | PostgreSQL | SQLite |
| --- | --- | --- |
| `ConstraintName` | the constraint's name (a primary key is `<table>_pkey` unless named); `null` for `NotNull`, whose error names the column and the table but no constraint | `null`: SQLite reports no name |
| `Table` | the table the violated constraint belongs to, without its schema (for a foreign key violated by a delete, or blocked by `RESTRICT`, the referencing table) | `null` |
| `Column` | the column, for `NotNull`; `null` for the other kinds, whose violation the server does not tie to one column | `null` |

SQLite names the constraint, table and column only inside the message text of its error, and the library does not
parse text, so it reports the kind and nothing else. Every other code stays the driver's exception: on PostgreSQL the
other `23xxx` states (such as `23P01`, an exclusion constraint), on SQLite the plain `19` result and the trigger,
data type, function and virtual table codes. `PostgresProvider.ConstraintKindOf(sqlState)` and
`SqliteProvider.ConstraintKindOf(extendedResultCode)` are these two tables as code.

`ConstraintColumns.ForAsync(ctx, name)` reads the columns of a constraint or an index by name. SQLite gives a table
constraint no name of its own, so a name is resolved as an index (a `CREATE UNIQUE INDEX`, or the automatic index of a
constraint) and a constraint name that is not an index name has no columns.

A parent delete or update that an `ON DELETE`/`ON UPDATE RESTRICT` key blocks (the library's own documented parent action,
[`ReferentialAction.Restrict`](relations.md)) differs between the providers. PostgreSQL reports `23001`
(`restrict_violation`) with the constraint name and the referencing table, exactly as it does for `23503`, so it is a
`ConstraintViolationException` of `Kind` `ForeignKey` there. That holds for the engine's own `RESTRICT` block; the kind is
read from the SQLSTATE alone, as for every mapped state, so a user `RAISE EXCEPTION` with `ERRCODE = 'restrict_violation'`
is classified `ForeignKey` too, with no constraint name or table. SQLite reports the extended result code `1811`
(`SQLITE_CONSTRAINT_TRIGGER`), which a trigger `RAISE` reports too and which carries no constraint name, so no structural
signal separates the two causes and the library leaves it unclassified: the caller receives the driver's `SqliteException`.
The default `NoAction` key and every missing-parent write are `ForeignKey` on both providers. Portable code that must
handle a `Restrict` block catches both shapes: a `ConstraintViolationException` of kind `ForeignKey`, or a `SqliteException`
with `SqliteExtendedErrorCode` `1811`, which on SQLite is a hint and not proof of a foreign key.

A statement is read by the `ISqlProvider.ClassifyConstraintViolation` of the provider of the context that compiled it:
nothing is shared between contexts, so what one context's provider reports never depends on which other contexts or
providers the process has made, or in which order. A provider that implements `ISqlProvider` and does not override the
member classifies nothing, and a provider that wraps another, such as a decorator that changes one limit, must forward
the call to the provider it wraps (`ConstraintViolationException? ClassifyConstraintViolation(DbException error) =>
inner.ClassifyConstraintViolation(error);`): a wrapper that leaves it out hides the wrapped provider's translation, and
its context then throws the driver's exception. A wrapper is also a provider that is not one of the library's own for the
typed executors of `OrmContext` and `UnitOfWork`: its context runs the `Node` form only, and a `Statement` it compiles is
refused (see [Run a typed statement](queries.md#run-a-typed-statement)).

### Enums and null comparisons

- An enum column is stored as its member name, so a database ranks two of them alphabetically and not by value. A
  `Where` that compares an enum column with `<`, `<=`, `>` or `>=` (also through an `(int)` cast), and an `OrderBy`,
  `OrderByDescending`, `ThenBy` or `ThenByDescending` over an enum column, are refused with a `NotSupportedException`
  that names the column and its type; nothing is executed. Equality, inequality and `Contains` on an enum column work.
  `AggregateMin`, `AggregateMax`, a grouping's `Min` and `Max` and a view column's `Min` over an enum column, and
  `OrderByKey` on a grouping whose key is an enum column, are refused the same way (the answer or the order would be the
  alphabetical one). `GroupBy` on an enum column, and an order by an aggregate, still work: a group key is read as the
  enum value, a nullable enum key as `null` for the NULL group, and a stored name that is not a member raises an
  `OrmEnumValueException` that names the table, the column and the accepted members, as a row read does.
  To rank by value, keep an integer column beside the enum and order or compare that, or sort the rows in memory.
- `Where` follows SQL, not the C# lambda, where NULL is concerned. `x.Body != "a"` and `!(x.Rank == 4)` are `<>` and
  `NOT (=)`, which are not true for a row whose column is NULL, so that row is left out; the lambda would keep it.
  To keep the NULL rows, say so: `x.Body == null || x.Body != "a"`, or `!Db.NullSafeEquals(x.Body, "a")`.
  A relational comparison with a NULL value is refused, see the next bullet.
- A relational comparison (`<`, `<=`, `>`, `>=`) of a column with a null value (`nullable < n.Level` when the variable
  holds null, or a null literal) is refused with a `NotSupportedException` that names the column: SQL never makes it
  true, so it used to render a predicate that selected no row. `== null` and `!= null` are `IS NULL` and `IS NOT NULL`
  as before; test with those, or pass a value that is not null.
### Filtering and parameter limits

- `Contains` over a column binds one parameter per value, so a list that would take a statement past the bind limit of
  the provider (32766 on SQLite, 65535 on PostgreSQL, counting the values already bound by earlier terms) is refused
  with a `NotSupportedException` that names the count and the limit; split the list into
  batches. A string that is asked to
  contain a string column (`"abc".Contains(x.Code)`) is refused too: it is a substring test, not an `IN` list.
  `StartsWith`, `EndsWith` and `Contains` over a column with a null value throw `ArgumentNullException`, as the C# call
  does, instead of matching every row; the `(value, ignoreCase, culture)` overloads ignore case when `ignoreCase` is
  true.
### Cancellation, masking, and writes

- No `Query<T>`, `Grouping` or `OrmExec` method takes a `CancellationToken` yet, except the executor of a typed statement
  (`ExecuteAsync`, `ScalarAsync` and `RowsAsync` of `OrmContext` and `UnitOfWork`); a running statement is cut short by
  the command timeout or by closing the connection. Adding the parameter to every terminal is one change of the public
  surface and is not done piecemeal.
- `Redact` and `RedactWhen` mask the column in every read that returns it row by row: the rows, `ProjectAsync`,
  `ProjectColumn` with `ProjectionAsync`, and `ScalarAsync`. An aggregate, a `GroupBy` key or a grouping's aggregate
  over a masked column is refused with a `NotSupportedException` that names the column, because it would hand back
  what the mask hides. A `Where` on a masked column still filters; the mask hides values, not the existence of rows.
- `SumAsync` returns a `long`, so it is refused with an `InvalidOperationException` for a `double`, `float` or `decimal`
  column (it used to round a sum of 0.4 to 0). Add the column with `AggregateSum` and read it from `AggregatesAsync`,
  which keeps the type.
- An upsert `UpsertSet.Increment` counts a NULL counter from zero (`COALESCE(column, 0) + n`), as `SetIncrement` does.
  `OnConflict.DoUpdate` with no `UpsertSet` is refused with an `InvalidOperationException` (it used to be written as
  `DO NOTHING`, and on a `[SoftDelete]` entity without the live-row guard); pass the sets, or use
  `OnConflict.DoNothing`.
- A `Where` comparison (`==`, `!=`, `<`, `<=`, `>`, `>=`) needs a column of the queried entity on at least one side.
  A comparison with none (a member of a captured object against a value, arithmetic over a column against a value, or
  two values) is refused with a `NotSupportedException` that names both operands; nothing is executed. Compare a
  column with a value, or work the value out first and pass the result. The same refusal applies to a column selector
  (`OrderBy`, `ThenBy`, `Redact`, an aggregate or a `Set` target) that is such a member and not a column of the row.

## Reading a table by name: the value map

A whole-row read of a table named at run time ([Read a table by name](queries.md#read-a-table-by-name)) gives each column the
CLR type its native type has in this map; there is no capability for it and nothing in the capability matrix, because the read
asks for nothing a provider can lack (a predicate that needs `ExactDecimal` or `JsonDocument` carries it through its nodes). A
NULL is always `null`. A native type the map does not hold refuses the table by the name of that column
(`TableReadError.UnsupportedColumnType`); nothing is converted.

### PostgreSQL

The type is the catalogue's `format_type` text; a parenthesised modifier is cut before the lookup (`numeric(12,2)` is looked
up as `numeric`, `timestamp(3) with time zone` as `timestamp with time zone`).

| Native type | `TableValueKind` | CLR value |
| --- | --- | --- |
| `smallint` | `Int16` | `short` |
| `integer` | `Int32` | `int` |
| `bigint` | `Int64` | `long` |
| `real` | `Single` | `float` |
| `double precision` | `Double` | `double` |
| `numeric`, `numeric(p,s)` | `Decimal` | `decimal`, exact; a NaN or a value outside the CLR range is `UnreadableValue` for the column, never rounded |
| `boolean` | `Boolean` | `bool` |
| `text`, `character varying(n)`, `character(n)` | `Text` | `string` (`character(n)` keeps its blank padding) |
| `uuid` | `Uuid` | `Guid` |
| `date` | `Date` | `DateOnly` |
| `timestamp with time zone` | `Timestamp` | `DateTime` of kind `Utc` |
| `timestamp without time zone` | `Timestamp` | `DateTime` of kind `Unspecified` |
| `jsonb`, `json` | `Json` | `Jsonb` (`jsonb` keeps its own key order, not the written one) |
| `bytea` | `Bytes` | `byte[]` |

An array, an enum, a domain, `interval`, `money`, a range and every other type are refused by column.

### SQLite

SQLite types a value, not a column: the declared type is an affinity. The kind of a column is the engine's own rule
(datatype3, section 3.1) applied to the declared type text, case-insensitively and in this order, after the two kinds the
library's own DDL writes into the stored definition of a text column.

| Declared type | `TableValueKind` | CLR value |
| --- | --- | --- |
| text column with the `orm_decimal` collation (a library `decimal`) | `Decimal` | `decimal`, exact |
| text column with the `json_valid` check (a library `json`) | `Json` | `Jsonb` |
| `boolean` exactly | `Boolean` | `bool` (a stored 0 or 1; any other value is `UnreadableValue`) |
| contains `INT` | `Int64` | `long` |
| contains `CHAR`, `CLOB` or `TEXT` | `Text` | `string` |
| contains `BLOB` | `Bytes` | `byte[]` |
| contains `REAL`, `FLOA` or `DOUB` | `Double` | `double` |
| anything else: no declared type and every `NUMERIC`-affinity spelling (`numeric`, `decimal(p,s)`, `datetime`, `date`) | refused by column | |

A uuid, a timestamp and a date are declared `text` by the library's own DDL, so they read as `string`: the canonical text the
library wrote (a uuid in its `D` form, a timestamp in the library's UTC text), where PostgreSQL gives `Guid`, `DateTime` and
`DateOnly`. A host that knows its column is a uuid parses the text. The driver's typed getters convert silently (text that is
no number reads as 0), so each reader first requires the storage class of its declared kind and a value stored as anything
else (text in an `integer` column, a real in an `integer` column, anything but a blob in a `blob` column) is `UnreadableValue`
for its column. A stored definition that the library's column reader cannot split (a clause outside its allow-list) does not
fail the read: its decimal and JSON kinds are then unknown and that column reads as its declared type, which is `string`.

## JSON on SQLite

### Storage and functions

JSON documents (`Jsonb`, the `Db.Json*` and `Db.MovedField*` markers, `OrderByJsonKey*`, `SetJson*`) are declared
`Emulated` on SQLite (`JsonDocument=Emulated` in its capability manifest) and behave as on PostgreSQL's `jsonb`, which
one shared behavioural suite checks on both providers. A JSON column is `text` guarded by `CHECK (json_valid(column))`
(not a `jsonb()` blob, which the ADO reader returns as bytes and `json_valid` rejects by default). Every document the
library writes passes through `orm_json`, which rejects what `jsonb` rejects (a NUL escape, a lone surrogate, malformed
text) and stores the canonical form: keys ordered by length then bytes, the last duplicate kept, numbers and escapes
printed as PostgreSQL prints them, non-ASCII text unescaped. The operations are connection functions the provider
registers on every connection it opens (`orm_json_text`, `orm_json_has`, `orm_json_array_has`, `orm_json_concat`,
`orm_json_remove`, `orm_json_object`, `orm_json_int`, `orm_json_number`, `orm_json_number_text`, `orm_json_double`, `orm_json_boolean`,
`orm_epoch_millis`, and for custom-field queries `orm_json_field` and `orm_json_instant`), not SQLite's own `->>`, `json_patch` and `json_extract`, because those differ from `jsonb` in ways
a statement cannot paper over: `->>` returns the JSON type, so a number sorts before text (`9` before `10`, where text
order puts `10` first) and a key starting with `$` is read as a path and raises an error; `json_patch` removes a key set
to null and merges nested objects where `||` keeps the null and replaces the nested object; an integer past int64
read through `json_extract` or `->>` becomes a REAL. A key is always a member name, never a path. A number comparison
uses the same input grammar as PostgreSQL's `numeric` (and `double precision` for the moved-number order), checked
against a server over thousands of seeded strings.

The library registers these functions, and the others it writes into a schema object (`orm_decimal_fits` in the CHECK of
a decimal column, `orm_ilike`, and the `orm_decimal_sum` and `orm_decimal_average` aggregates), through the engine API
with `SQLITE_INNOCUOUS`, so a decimal column, a `[View]` and an index over them also work when `PRAGMA trusted_schema` is
off.

### Differences from PostgreSQL

The shared tests cover the differences below.

- **Numbers:** Comparisons use IEEE double, so integers differing past 2^53 compare equal. Hexadecimal floats and NaN read as no number.
- **Custom-field reads** ([`Db.CustomField<T>`](queries.md#filter-and-order-on-a-custom-field)): `orm_json_field(document, name, kind)` returns
  the value by the JSON kind it must be (`'text'`, `'number'`, `'boolean'`, `'instant'` as integer microseconds since the epoch,
  `'present'`) and NULL for an absent key, JSON null, another kind or a string that is no moment; it never raises, and
  `orm_json_instant(text)` converts the bound moment of the comparison. Both are deterministic, so they are legal in an index
  expression. On PostgreSQL the same read is `CASE WHEN jsonb_typeof(...) = '<kind>' THEN ... END` over immutable functions
  only (text, number, boolean and presence reads can be indexed), while the moment read goes through a stable `timestamptz`
  cast behind a format test and is query-only (`TypedJsonKeyIndex` stays `None`). A moment is compared at the microsecond on both.
  A `Number` or `Boolean` `IndexTerm.JsonKeyOf` is refused by name on PostgreSQL for the same capability, because its read
  (a validity test, `pg_input_is_valid`) is not immutable; index a number or a flag there with `IndexTerm.CustomFieldOf`.
  A custom-field index ([`IndexTerm.CustomFieldOf`](migrations.md#index-a-custom-field), ORML-312) is the same expression as the query's, so text, number and boolean fields are indexed on both providers and an instant field on SQLite only.
- **Custom-field decimals in a query:** `Db.CustomField<decimal>` (and the other number kinds) reads a stored number as `numeric` on PostgreSQL and as an IEEE double on SQLite (`orm_json_field` with kind `number`), by design, as `orm_json_number` does. A `decimal` with more than about 15 to 17 significant digits therefore compares exactly on PostgreSQL and rounded to a double on SQLite: stored `1` and `1.0000000000000000001` are two rows for `== 1.0000000000000000001m` on PostgreSQL and both match on SQLite, and `> 1m` matches one row on PostgreSQL and none on SQLite. The value read back through `CustomFields.Get<decimal>` is exact on both. An [index over a `decimal` custom field](migrations.md#index-a-custom-field) inherits it: on SQLite it holds the double, so it is as precise as the comparison.
- **Custom field numbers:** A [custom field](entities.md#custom-fields) number is read through its stored text, not through these comparisons: a `decimal` keeps its scale (`1.50` stays `1.50`) on both providers, and a `double` comes back with the same value although the canonical form may print it again.
- **Text:** Text order is SQLite's byte order (PostgreSQL's under a `C` collation, not under others). A custom-field text read
  (`Db.CustomField<string>`, `Guid`, `DateOnly`) states `COLLATE "C"` itself on PostgreSQL, so it orders by bytes, as on SQLite, whatever
  the database's collation is.
- **External writes:** A document written outside
the library is stored as written (the check still refuses malformed text) though every read treats it as canonical.
- **Storage types:** `orm_json_object` takes its JSON type from the SQLite storage class, so a boolean it is given becomes a number; a double
parameter compared to a text member keeps SQLite's spelling (`1.0`, not `1`), while booleans and decimals are bound as
PostgreSQL prints them.
- **Restrict foreign keys:** A parent delete or update blocked by an `ON DELETE`/`ON UPDATE RESTRICT` key is a
  `ConstraintViolationException` of kind `ForeignKey` on PostgreSQL and the driver's `SqliteException` (extended code
  `1811`, shared with a trigger `RAISE`) on SQLite; see [constraint violations](#constraint-violations).
- **Connection requirements:** A statement that uses the functions cannot run on a bare connection to the same file, which
has none of them; and the refusals of malformed input are SQLite errors where PostgreSQL's are server errors, both
`DbException`s.

## Sharding across files

The optional `IShardingProvider` port (row sharding of one table across database files, see [Shard one table across
SQLite files](sharding.md)) is implemented by the SQLite provider only. It is not a capability and `ISqlProvider` has no new
member: PostgreSQL and any provider written before the port refuse `OrmLite.OpenShardedAsync` with
`ShardingRefusalKind.UnsupportedProvider` before any connection opens.

## Node visitors and compatibility

A visitor that implements `INodeVisitor` directly and was written for 0.1.0 compiles, loads and visits every 0.1.0 node, whatever the library has added since. A node added after that release is refused by name, at the first such node it meets: a member `INodeVisitor` gained has a default body, never an abstract one. A `StandardSerializer` subclass written for 0.1.0 loads as well, but it does not get that refusal for every later node (see **What a `StandardSerializer` subclass gets**). This covers visitors, walkers and serializer subclasses; it does not cover a binary built for 0.1.0 that constructs or deconstructs a `Select`, a `RowLock` or the SQLite provider's `SqliteDropObject`: their primary constructors gained a positional parameter since 0.1.0 (`Select.With`, `RowLock.Wait`, `SqliteDropObject.Schema`), so such a binary fails with a `MissingMethodException` until it is rebuilt (a copy with `with` is not affected).

**Supporting a node.** On a visitor that implements `INodeVisitor` directly, write `Visit(X)` for the node; on a `StandardSerializer`, override `Visit(X)` (the members of `StandardSerializer` for the nodes added since 0.1.0 are `virtual`, so a serializer built on it needs no change). A default body is seen through the interface type only: a call written against your visitor class never reaches it, but `Node.Accept` always does, so call a visitor through `INodeVisitor` (or through `node.Accept(visitor)`) in your own tests.

**What a 0.1.0 visitor gets.** The `Visit` of a node it does not know throws a `NotSupportedException` that names the node and the visitor, `With is not supported by MyVisitor: it has no Visit(With); implement the member, or forward it to the visitor this one wraps.`, before it writes or visits anything. It never skips a node it is handed: a skipped `CreateSequence` or `DecimalLit` would be silently wrong SQL, and a skipped `With` or `UnionAll` would lose the parameters and capabilities under it. A visitor that wants a pass-through for a node overrides the member itself. A node held in a slot of a parent is reached through that parent. A `Visit` body that visits only the slots it knows does not see a slot added after 0.1.0 to a node that existed then (`ColumnDef.Check` holds a `CheckDef`, `Select.With` holds a `With`), so the later node there is neither refused nor visited; a body that walks the public `Node.Children()` (a parameter collector, a capability scan), which 0.1.0 already had, does see it and is refused by name.

**What a `StandardSerializer` subclass gets.** `StandardSerializer` has a `virtual` member for each of the 21 nodes added since 0.1.0, so a subclass written for 0.1.0 compiles, loads and needs no override. Of the 21 it writes standard SQL itself for 15 in every case, and for `AddConstraint` unless the node has `IfNotExists` (that form is decided against the live catalogue and has no static statement, so the base throws a `NotSupportedException` that says to run it through `MigrationRunner`); the other five are below, and are not written. `NewUuid` and `DropFunction` throw a `NotSupportedException` in their own words (`MyDialect has no spelling for a generated uuid.`, `... for a stored function.`); a provider that has a spelling overrides them. `SetComment` throws a `NotSupportedException` that says the node reaches the serializer only after the provider has lowered it (`DdlCompiler`). Only `CustomFieldRead` and `CustomFieldOperand` refuse with the text of the interface default quoted above.

**`LeftJoin` is not one of the 21.** It is a node added after 0.1.0 that is outside `INodeVisitor`: a visitor handles it by also implementing `ILeftJoinNodeVisitor` (one more member, `Visit(LeftJoin)`, which has no default body), and `LeftJoin.Accept` given a visitor that does not implement that interface throws a `NotSupportedException` with its own text, `Visitor does not support LeftJoin.`. The rule `write Visit(X) on INodeVisitor` above does not apply to it.

**Wrappers.** A visitor that wraps or forwards to another visitor must forward every member added since 0.1.0 as well as the old ones, or it refuses a node the visitor it wraps supports (the refusal says so: it names the visitor that has no member). The library does not enforce this; none of its own types wraps a visitor.

**Contributors.** A node added from now on is a new member of `INodeVisitor` with a refusing default body through the one internal helper `INodeVisitor.Unsupported`, never an abstract member, and a row in the refusal table of the unit tests (`tests/Unit/Neemle.OrmLite.Tests.Unit/Visitors`). The guard tests there fail on an abstract member that 0.1.0 did not have, on a member of 0.1.0 that gained a body or disappeared, on a `sealed` or static member, on a member without a row, on a `StandardSerializer` member that became abstract or that 0.1.0 had abstract and gained a body, and on one of the 21 serializer members that stopped being `public virtual`. The floor they compare with, the members of 0.1.0, does not change at a release; only a deliberate, owner-approved break raises it.

The members that gained a default body are listed in the [changelog](../CHANGELOG.md) entry "Every member added to `INodeVisitor` since 0.1.0 has a default body".
