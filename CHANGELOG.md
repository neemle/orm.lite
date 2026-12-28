# Changelog

All notable changes to the three packages (`Neemle.OrmLite`, `Neemle.OrmLite.Sqlite`, `Neemle.OrmLite.Postgres`)
are listed here. The three packages always carry one version.

## Unreleased

### Breaking changes

The library no longer keeps a row history with triggers (ORML-175, owner decision of 2026-12-10). The library is 0.x and
its policy, stated under 0.1.0, is that the API, the emitted code shape, the runtime type names and the namespaces may
change in any 0.x release, so this change is made in the next release; its version number and tag are the owner's.

- PostgreSQL: every drop and reference name over the 63-byte identifier limit is now refused, not cut by the server
  (ORML-407). Before, `DropTrigger`, `DropFunction`, `DropTable`, `DropIndex`, `DropView` and the other looked-up and
  referenced names reached the server, which cut them and could drop or change the object that starts with the same
  bytes. `IdentifierTooLongException` (new kinds `trigger`, `function` and `identifier`) is now thrown by
  `DdlCompiler.Validate`, `Render` and `Compile`, the migration runner before any statement of the run, and
  `StatementCompiler.Compile` for every `StatementKind` and for a node that is not a data statement, the soft-trash
  reads and `NextValue` included. `PostgresSerializer` used on its own and `Lower` followed by it are checked
  independently. A `Down` must now name an object as the server stored it (cut at a character boundary; read it from the
  catalogue). The members that are statement text stay unrefused: `PgName.Text` (except as the subject of a
  `PgComment`), `PgCast.Type`, `PgDeclare`, `PgQuery.Into`, `PgSetLocal.Setting`, `PgBlock.Tag`, `PgDataLiteral`,
  `RawSql`, `BareLit`, `SqliteStored` and `SqlitePragma`, as do string literals and migration versions. SQLite states no
  limit and is unchanged. No public member is added.
- The owned-table refusal does not check the public node `SqliteDropObject`, as it does not check a raw statement. A
  `RunAsync` that raises `LibraryOwnedObjectException` may already have created and read `schema_migrations`, since it
  does both before it validates the pending migrations, so the message of the refusal now says that no migration
  statement was executed, where it said that nothing was executed.
- `LibraryOwnedObjectException`, new since 0.1.0, has no public constructor: only the library raises it. The removed
  `(provider, kind, name)` constructor served a refusal of a trigger or function that no provider could reach.
- The default row history mode is `Off`. A `[SoftDelete]` entity with no `History` argument and no `OrmLiteRowHistory`
  build property keeps no history; in 0.1.0 every `[SoftDelete]` entity had the trigger history. Each entity that takes the
  default without saying so gets the new warning `ORMLITE067` (see Added).
- The `Trigger` mode is removed. Gone with it: `RowHistoryMode.Trigger` and `History = Trigger` (a compile error), the
  build property value `Trigger` (error `ORMLITE064`), `Capability.RowHistoryTriggers` (the capability and its line in the
  provider manifests, so the numbers of the `Capability` members after it move down by one, and a provider written
  elsewhere that declares it no longer compiles), the nodes `RowHistoryFunction`, `RowHistoryInstall`, `HistoryTableNode`,
  `HistoryChangedKeys`, `HistoryStateQuery`, `HistoryRevertUpdate` and `HistorySoftDeleteLookup` with their
  `INodeVisitor` members, the `row_history` table support, the history capture function and triggers on PostgreSQL and
  SQLite, the PostgreSQL actor stamp and the public `ISqlProvider.StampActorAsync` and `ClearActorAsync` (a provider written
  elsewhere that has them must delete them; nothing calls them), the public `OrmLiteSettings`, the build property
  `OrmLiteActorSetting`, the SQLite functions `orm_actor`, `orm_tx` and `orm_tx_at` (the library functions `orm_ilike`,
  `orm_json_*` and `orm_decimal*` stay), `ISqliteTriggerRegenerator` and the second constructor parameter of
  `SqliteProvider`. With them goes the whole history API: `RowHistoryRead`, `RowHistoryVersion`, `RowHistoryRevert`,
  `RevertRowLock`, the batch restore `SoftRestore` (`SoftRestoreRow`, `SoftRestorePlan`, `SoftRestoreRootState`,
  `SoftRestoreException`), `RowHistoryDdl`, `RowHistoryTable`, `EntityDescriptor.HistoryTable()` and
  `OrmSchema.HistoryTables`. The single-row restore of an entity in mode `Off` goes too, and that is every `[SoftDelete]`
  entity in this release: `Query<T>.RestoreAsync` throws `RowHistoryModeException` before any SQL is sent. The trash list
  (`SoftTrashRead.ListAsync`) returns `ActorUserId`, `ActorKind`, `XactId` and `ChangedAt` as `null`. `DbActor`, `DropTrigger`
  and `DropFunction`, the object-marker table, the foreign-key orphan guard, `schema_migrations` and `SchemaDiff` stay.
- The library no longer reads or writes `row_history`: rows that an earlier release captured in it are unreachable through
  the library. `row_history` is no longer a library-owned table (a migration may drop or change it, and `SchemaDiff` does
  not refuse it), and no trigger or function name is library-owned any more (`DropTrigger` of the old capture names is no
  longer refused with `LibraryOwnedObjectException`).
- Objects that an earlier release created are left in the database and are the database administrator's matter; this entry
  is the only statement about them in the changelog, and [row history](docs/row-history.md) has one short passage. A
  database created with 0.1.0 may hold the `row_history` table, the PostgreSQL function `row_history_capture` with the
  triggers `row_history_u` and `row_history_d`, and the SQLite triggers `orm_history_<table>_u` and `_d`. The library
  no longer creates, reads, writes, checks or drops any of them. A leftover SQLite capture trigger calls `orm_actor` and
  `orm_tx`, which the library no longer registers, so every `UPDATE` of that table fails with "no such function" until the
  administrator drops the trigger. A leftover PostgreSQL trigger keeps writing `row_history` with a `NULL` actor, because the
  library no longer sets the actor setting.
- The migration version prefix `9900_orm_history_reconcile_` is no longer produced: the history reconcile migration is
  not emitted, and `OrmSchema.Contributions` holds the baseline, the indexes, your migrations and the index reconcile.
- The `Orm` mode is not available in this release, and neither is the query member `Query<T>.IncludingVersions()`: both do
  not exist yet. A build that resolves an entity to `Orm` fails with `ORMLITE066`, and a hand-built descriptor of mode `Orm`
  makes `OrmSchema.Contributions` throw `RowHistoryModeException` (reason `NotAvailable`). When `Orm` comes, in a later
  release, it applies only to tables created in that mode, and converting an existing table is a manual migration of the
  database administrator: the library will generate none.
- Behaviour change (ORML-507): a guarded `AddForeignKey` in a hand-built `Script` is refused with
  `NotSupportedException` on both providers before any statement (SQLite planned it before), and PostgreSQL kind-checks a
  `DropForeignKey` in a `Script`, as SQLite does, so it no longer drops a constraint of another kind that carries the
  name. PostgreSQL also refuses a `Script` with `NotSupportedException`, before any statement, when a `DropForeignKey`
  follows a member of a kind that may add a constraint to its table (a `CreateTable`, `AddColumn` or `AddConstraint` on
  the table, a `RenameTable` to its name, a `RawSql` or a provider node). The rule goes by the kind of the member alone:
  such a member need not add any constraint.

### Added

- Online index build on PostgreSQL: `MigrationBuilder.CreateIndexConcurrently` and `CreateUniqueIndexConcurrently` (and
  `CreateIndex.Concurrently`) build with `CREATE INDEX CONCURRENTLY`, outside a transaction, and record the version after
  the index is valid. The new capability `Capability.OnlineIndex` is Native on PostgreSQL and None on SQLite, which
  refuses by name; a provider written elsewhere must state it. The index is the only operation of its migration, without
  `LockTimeout` or `StatementTimeout`; an invalid leftover is refused by name and never dropped. A PostgreSQL runner
  now waits for the run lock in short transactions, so a waiting runner does not deadlock with a build
  ([migrations](docs/migrations.md#build-an-index-without-blocking-writes-postgresql)).
  **Behaviour change:** on PostgreSQL a run inside an ambient `TransactionScope`, which is not supported, now fails
  when it has to wait for the run lock ([migrations](docs/migrations.md#apply-pending-migrations)).
  A `lock_timeout` of a day or more bounds that wait as elapsed time, also across a daylight saving transition.
- Neutral sequences (ORML-173): `NextValueAsync(sequence)` and `NextValuesAsync(sequence, count)` on `OrmContext` and
  `UnitOfWork`, on PostgreSQL and SQLite. New public surface, all additive: the node `NextValue`, `INodeVisitor.Visit(NextValue)`
  (its default body refuses by name), those four methods and the exceptions `UnknownSequenceException` and
  `SequenceExhaustedException`. SQLite now serves the `Sequence` capability as Emulated: `CreateSequence` and `DropSequence`
  keep the sequences as rows of the library's table `orm_sequences`, and `ORMLITE016` no longer reports them there. On SQLite
  a draw inside a unit of work is undone by its rollback, which PostgreSQL never does. **Behaviour change:** `orm_sequences`
  is now a library table on SQLite, so a typed migration operation on a table of that name, a whole-row read of it and a
  schema-diff scope that names it are refused. See [Sequences](docs/migrations.md#sequences).
- Row versions, mode `Orm` (ORML-175): the entity's own table keeps every version of a row, written by the library in
  one transaction, with the hidden columns `_ver`, `_cur`, `_at`, `_actor` and `_tx`, the primary key (key, `_ver`) and a
  unique index over (key, `_cur`). Ordinary reads see current versions; `Query<T>.IncludingVersions()` shows the rest.
  `QueryScope` (`None`, `IncludeDeleted`, `IncludeVersions`) is the new last argument of `StatementCompiler.Compile`,
  and the live term of a soft-deleted entity is now added in one place when a statement is compiled (a statement of a
  hand-built tree over a `[SoftDelete]` table that was written with its own `IS NULL` term now carries it twice, harmlessly;
  one written with `IS NOT NULL` needs `QueryScope.IncludeDeleted`). `RowVersionConflictException` is new; `ORMLITE066` is
  retired because `Orm` now builds. Only tables created in the mode are versioned; an existing table is converted by a
  manual migration (see docs/row-history.md). `Query<T>.RestoreAsync` of an `Orm` entity writes a new version; the hierarchy
  walks follow current versions; a read lists the model columns, never `*`, so no hidden column reaches the reader; the
  write pair runs under a savepoint inside a unit of work, and its flip is bound to the version that was read, so a
  concurrent writer that superseded a row makes the write throw `RowVersionConflictException` instead of overwriting the
  newer row. A typed statement (`OrmContext.ExecuteAsync`, `ScalarAsync`, `RowsAsync` of a `Node`) reads current
  versions and is refused by name (`RowHistoryModeException`, reason `NotAvailable`) when it updates or deletes an `Orm`
  table, and so is a statement compiled by hand with `StatementCompiler.Compile`; graph reads and the generated loaders read the current version of a related `Orm` entity; `OrmExec.UpdateAsync` and `DeleteAsync` write versions; a schema with foreign keys and an `Orm` entity is refused by name from `OrmSchema.Baseline` too; a view over an `Orm` table is written with the current-version term; a migration operation that updates, deletes, conflict-updates, copies or matches the rows of a table the model keeps as `Orm` and that carries `_ver` and `_cur`, whatever node carries it, is refused by name; the trash list (`SoftTrashRead.ListAsync`) lists current versions only; a bare `TableRef` of an `Orm` table reads current versions; SQLite matches an `Orm` table name without regard to the case of ASCII letters; the body of a `PgBlock` and of a `PgExecuteStatement` is judged like any statement; a projection that would return a hidden version column (`SELECT *`, `RETURNING *`, a named `_ver`) is refused by name; `SetPredicate` with a subquery over the written table or a view entity is refused by name; a PostgreSQL view that names an `Orm` table through `PgExists`, `PgScalar` or `PgRelation` is refused by name; in a migration unit with a `RenameTable` a data operation on either name is refused; `Serialize` called directly on a serializer refuses a tree that names an `Orm` table; a compiled write of an `Orm` table runs with `ExecuteAsync` only; a second type on an `Orm` table is refused at registration unless it keeps the same columns in mode `Orm`; anything else the one pass cannot give the current-version term to is refused by name (see docs/row-history.md, "The one rule"); `ReadTableAsync` and `StreamTableAsync` return the current version and no hidden column; `PurgeAsync` returns the keys purged for both forms; `Query<T>.UpsertAsync` with `OnConflict.DoUpdate` of an `Orm` entity is refused by name. Not yet: foreign
  keys to an `Orm` table, `UPDATE ... RETURNING`, an upsert of an `Orm` entity, the history API and the actor and
  transaction columns (written as NULL).
- `RowHistoryModeException` and the warning `ORMLITE067` (ORML-175). `RowHistoryModeException` (an
  `InvalidOperationException`; `Table`, `Mode`, and `Reason` of the new enum `RowHistoryRefusal`, `Disabled` or
  `NotAvailable`) is what `Query<T>.RestoreAsync` throws, before any SQL, for an entity in mode `Off`, and what
  `OrmSchema.Contributions` throws for a hand-built descriptor of mode `Orm`. `ORMLITE067` is a warning, one for each
  `[SoftDelete]` entity whose mode is implicit (no `History` argument and no `OrmLiteRowHistory`): it names the entity,
  says the mode is `Off` and gives the two ways to silence it, `History = RowHistoryMode.Off` on the entity or
  `OrmLiteRowHistory` set to `Off`. It ships in the first minor release with the default `Off` and is removed in the minor
  release after it; under `TreatWarningsAsErrors` an implicit declaration fails the build. See
  [row history](docs/row-history.md#history-modes) and [diagnostics](docs/generator-diagnostics.md#soft-delete).
- `UnitOfWork.CommitAsync` refuses a unit whose PostgreSQL transaction the server aborted (ORML-419): after a statement of the
  unit failed or was cancelled (by any path, the typed members, a query, a repository or the unit's own connection) PostgreSQL
  answers COMMIT with ROLLBACK, so `CommitAsync` used to return and `Committed` to read true while nothing was kept. It now asks
  the server with one `SELECT 1` in the unit's transaction and throws the new `TransactionAbortedException` (the driver's 25P02
  is its `InnerException`), commits nothing and leaves the unit disposable. A unit that undid the failure with `ROLLBACK TO
  SAVEPOINT`, or never failed, commits as before; SQLite and a provider written elsewhere are asked nothing. Cost: one round
  trip per PostgreSQL commit. See [queries](docs/queries.md).
- One required set of test steps and gates in the CI guard (ORML-296): `scripts/StageShape.cs` holds `GateTable()`,
  a row per test step (the main step, its zone rerun, the ports project, the Unit tier and the three Integration
  parts) with its project, TRX, allow-list and witness list, and one rule set over every row: exactly one step
  writes the TRX and runs the project, exactly one step is the whole gate command `SkipGate.cs -- check
  TestResults/<trx> <allow-list> --require-postgres <witness>` after it, and every `dotnet test` step and skip-gate
  command of `ci.yml` belongs to a row. A `ci.yml` that loses a tier's step or gate, points a gate at other lists or
  drops its witness now fails `StageShape.cs -- check` with the row named; `check` also fails on a test project or a
  `tests/*-allowlist.txt` or `*-witness.txt` file that no row names. See [The steps of the CI test
  job](docs/development.md#the-steps-of-the-ci-test-job).
- Dependency audit gate in CI (ORML-414): `scripts/DependencyAudit.cs` (`self-test` and `check`) runs in the `1 static` job, its
  check after the strict Release build, and fails on a High or Critical vulnerable package, direct or transitive, in any
  project of the solution (the message names project, package, version, severity and advisory), on audit data it could not read
  (empty or unparseable output, unknown JSON version, a `problems` list, an unrestored project, an unreachable source after 3
  tries), and on a `NuGetAudit=false` (or `NuGetAuditMode=direct`) outside its closed exempt list (the four NativeAOT smoke projects and the run-time consumer
  texts, each with a reason) or an exempt entry that no longer sets it. `Directory.Build.props` is unchanged (NU1901-NU1904 stay
  warnings in the build). `scripts/StageShape.cs` pins both steps, their order after the build and that nothing masks their exit
  code. A new High or Critical advisory now reds every pull request, push and tag, and so blocks a release, until the package is
  bumped (provisional policy, owner decision open). See [Dependency audit](docs/development.md#dependency-audit).
- Trigram indexes are created on a real PostgreSQL in CI (ORML-440): `tests/compose.yaml` gains a second throwaway server, the
  service `postgres-ext`, from the official `postgres:19-alpine` image (the same major as `neemle/pg.lite`, which has no
  `pg_trgm`), on 127.0.0.1 only at host port 55434, with its data in a tmpfs on `/var/lib/postgresql` and a `pg_isready`
  health check over TCP. The Integration step that runs the Postgres-named classes sets `ORMLITE_TEST_POSTGRES_EXT` for it; no
  other step does, and the `aot-smoke` job starts only the first server by name. The new class `PostgresTrigramIndexTests`
  creates the plain, `lower()`, JSON-key, collated and two-term trigram indexes the library renders, reads the catalog for the
  `gin` access method and the `gin_trgm_ops` operator class, runs a `LIKE` read that must use each index, drops them through the
  derived revert, and checks that the server refuses `DESC` and `NULLS FIRST/LAST` on a trigram term; it is in the witness list
  of part 2 and in no allow-list, so a run that skips it fails the gate. `Trigram_without_extension_on_postgres` is unchanged and
  still proves the refusal on the first server. `scripts/WorkflowShape.cs` judges the second service (image form, health check,
  loopback ports, tmpfs, no volumes), where the variable may be set, the step that logs the image ids and digests and the
  service name of the `aot-smoke` compose step, and `scripts/ComposeCoherence.cs` requires the same major
  as the first server and three different host ports. Not claimed: locale-dependent or non-ASCII trigram extraction, a collation
  other than `C`, speed. See [Run the CI test matrix](docs/development.md).
- The real `standard_conforming_strings` on/off case runs on a PostgreSQL 18 in CI (ORML-441): `tests/compose.yaml`
  gains a third throwaway server, the service `postgres-18`, from the official `postgres:18-alpine` image, on 127.0.0.1
  only at host port 55435, with its data in a tmpfs on `/var/lib/postgresql` and a `pg_isready` health check over TCP
  (PostgreSQL 19 refuses the off setting with SQLSTATE `0A000`, so the case needs a server below 19; 16 and 17 are
  supported and are not run in CI). The Integration step of part 2 sets `ORMLITE_TEST_POSTGRES_18` for it and no other
  step does. The new class `PostgresStandardConformingStringsTests` creates the JSON-key index of every attack key (a
  backslash, a quote, both, a trailing backslash, a dollar tag, line breaks, non-BMP text) on the plain path and on the
  reconcile path under `standard_conforming_strings` on and off, with the setting applied to every session the library
  opens and checked first, requires identical definitions and identical reads under the two settings, and checks that
  the library's literal is the C# text byte for byte on a server below 19; it is in the witness list of part 2 and in no
  allow-list, so a run that skips it fails the gate. `scripts/WorkflowShape.cs` judges the third service (image form,
  health check, loopback ports, tmpfs, no volumes) and where its variable may be set, and `scripts/ComposeCoherence.cs`
  requires major 18, different from the first server's, and four different host ports. See [Run the CI test
  matrix](docs/development.md).
- Whole-row read of a table named at run time, with no entity class (ORML-291): `OrmContext` and `UnitOfWork` gain `ReadTableAsync(table,
  options)` (a `TableReadResult` of every row) and `StreamTableAsync(table, options)` (a cold `QueryStream<TableRow>`). A row is a
  `TableRow` over a `TableSchema`: the table's columns in the catalogue's order (`TableColumnInfo`: name, native type, nullable,
  `TableValueKind`), each value of the provider's documented CLR type (an exact `decimal`, `Jsonb`, a UTC `DateTime`, `Guid`,
  `byte[]`, NULL as `null`; the value map is in [Provider capabilities](docs/providers.md#reading-a-table-by-name-the-value-map)),
  addressable by position and by name. `TableReadOptions` takes an optional typed `ColumnPredicate`, an `OrderBy` of `TableOrder`
  (NULLs last), `Limit` and `Offset`; no member takes SQL text or a node. The catalogue and the rows are read under ONE
  connection (one lease per call or enumeration; a unit of work uses its own connection and transaction, `ForReads()` reads the
  replica), and the call is refused by name before the data statement: an invalid name, a `sqlite_` object and a negative
  option as an argument, the library's own tables as `LibraryOwnedObjectException`, and an absent table, a view, an unknown column
  and a column of a type the read does not map as `TableReadException` (`UnknownTable`, `UnknownColumn`, `UnsupportedColumnType`;
  a value its kind cannot hold is `UnreadableValue`; no message carries a stored value). The read is the table as stored: no
  soft-delete, visibility, mask or redaction applies, the buffered list and a single value are uncapped, and the values of the
  predicate are literals of the statement text, so they reach `StatementEvent.Text`. The stream plans from the catalogue at its
  first advance, on its own lease. New public types: `TableReadOptions`, `TableOrder`, `TableReadResult`, `TableSchema`,
  `TableColumnInfo`, `TableValueKind`, `TableRow`, `TableReadError`, `TableReadException`. No new capability; the provider port
  behind it is internal. See [Read a table by name](docs/queries.md#read-a-table-by-name) and [Stream a table by
  name](docs/streaming.md#stream-a-table-by-name).
- CHECK constraints in migrations (ORML-281): `TableBuilder.Check(name, predicate)` and `ColumnCheck(column, name, predicate)` (extensions in
  `TableConstraints`; the published `Column` and `DecimalColumn` signatures are unchanged) declare a named `CONSTRAINT name CHECK
  (...)` inside `CreateTable`, at the table level and as a clause of an already declared column; `MigrationBuilder.AddCheckConstraint(table,
  name, predicate, ifNotExists = false)` adds one to an existing table (one native statement on PostgreSQL, which validates the
  rows; a table rebuild on SQLite, where `AlterConstraint` is emulated, rows that violate it failing the migration with nothing
  changed) and `DropCheckConstraint(table, name, ifExists = false)` drops a check by name and only a check: a unique, foreign key or primary
  key constraint carrying the name is refused by name, pointing at `DropConstraint`. The condition is the typed `ColumnPredicate`; a clock
  term (`ColumnValue.Now`) is refused by name on both providers, a column the predicate names that the table does not declare and a
  duplicate constraint name in one `CREATE TABLE` (column-level checks included) are refused when the table is declared, and a name or
  predicate column over 63 bytes is refused on PostgreSQL in every form. `ifNotExists: true` adds nothing when the table holds a
  constraint of that name, of any kind, decided by `ISchemaCatalog.ConstraintAsync`, with no static statement. The plain add is
  reversible (derived inverse `DropConstraint { OnlyKind = Check }`), the guarded add is unknown and `DropCheckConstraint` is lossy. A
  check added to or dropped from a library-owned table is refused with `LibraryOwnedObjectException`; `BuilderCapabilities` and
  `MigrationScan` know both members. New public node `CheckDef` (a `TableConstraintDef`) and the `ColumnDef.Check` init property;
  `DropCheckConstraint` has no node of its own (it is `DropConstraint` with `OnlyKind = Check`). No new capability. See
  [CHECK constraints](docs/migrations.md#check-constraints).
- Unique constraints and composite keys in migrations (ORML-286): `TableBuilder.PrimaryKey(params string[] columns)` and
  `Unique(string name, params string[] columns)` (extensions in `TableConstraints`, as `ForeignKey` is) declare a table-level
  `PRIMARY KEY` and a named `CONSTRAINT name UNIQUE (...)` inside `CreateTable`, columns in call order; and
  `MigrationBuilder.AddUniqueConstraint(table, name, columns, ifNotExists = false)` (a column-list member and a single-column
  member) adds a named unique constraint to an existing table: one native statement on PostgreSQL, a table rebuild on SQLite
  (`AlterConstraint` is emulated there), a repeated tuple refused by the database and rows that already repeat it failing the
  migration with nothing changed. `ifNotExists: true` adds nothing when the table already holds a constraint of that name, of
  any kind (the match is the name alone), decided by `ISchemaCatalog.ConstraintAsync` and with no static statement. The key
  `PrimaryKey` writes is unnamed and is the same text an entity composite key gets (PostgreSQL names it `<table>_pkey`, SQLite
  keeps no name; `CatalogColumn.KeyPosition` carries it on both). The plain add is reversible, with the derived inverse
  `DropConstraint { OnlyKind = Unique }`, which refuses a name that now carries another kind; the guarded add is classified
  unknown and has no derived `Down`. A constraint added to a library-owned table is refused with `LibraryOwnedObjectException`;
  `BuilderCapabilities` and `MigrationScan` know the member (`ORMLITE016` for a constant `ifNotExists: true` where `CatalogGuard`
  is `None`, `ORMLITE017` for a guarded add declared `Reversible`). New public nodes: `TableConstraintDef` (the abstract base of
  a named table-level constraint), `UniqueDef`, `AddConstraint` (with the `IfNotExists` init property) and the
  `DropConstraint.OnlyKind` init property (null, the default, drops a constraint of any kind as before). No new capability and no
  change to `ISchemaCatalog` or `CatalogConstraint`. See
  [Table constraints](docs/migrations.md#table-constraints-unique-and-composite-keys).
- Custom fields (ORML-310): an entity declares one property of the new type `CustomFields`, and the ORM stores it in one hidden
  `NOT NULL` JSON object column (the empty object as its default; `jsonb` on PostgreSQL, JSON text with `CHECK (json_valid)`
  on SQLite). The bag has `Get<T>`, `TryGet<T>`, `Set<T>`, `Remove`, `Contains`, `Names` and `Count` over the value types
  `string`, `bool`, `int`, `long`, `decimal`, `double`, `Guid`, `DateOnly`, `DateTimeOffset`, `IReadOnlyList<string>` and
  `JsonLiteValue`: a `decimal` keeps its scale, a `DateTimeOffset` its offset, a list its order; `Set<string>(name, null)` (or `Remove`)
  removes the field and a stored JSON `null` reads as absent. A field name matches `[A-Za-z_][A-Za-z0-9_]{0,62}` (case-sensitive) and a bad one
  is an `ArgumentException` before any statement. A read that is absent, of another JSON kind or out of range is one
  `CustomFieldException` naming the field, the type asked for and the stored kind. `Query().SetCustomField` and
  `RemoveCustomField` change one key in one `UPDATE` (the other keys are untouched, a key committed meanwhile survives, the name
  and the value are bound, every grammar name works, upper case included; `JsonDocument` capability). A whole-entity insert,
  update, upsert, `InsertMany` or graph save writes the whole bag and replaces the stored object (last writer wins; use
  `SetCustomField` for one key). New diagnostics: `ORMLITE057` (a second `CustomFields` property), `ORMLITE058` (a view, a
  calculated or `[NotAColumn]` property, `[JsonColumn]`, `[Embedded]`, a nullable type, the key, a static or an unreachable property),
  `ORMLITE059` (a value type outside the eleven at a call, an analyzer), and `ORMLITE055` now also refuses a `CustomFields`
  property on a single-table variant (declare it on the root). `ORMLITE015` names a `CustomFields` property against a provider
  without `JsonDocument`. The `Neemle.OrmLite.Runtime` assembly now references `Neemle.JsonLite` (the one pinned version, the same
  package a `[JsonColumn]` already uses), so the `Neemle.OrmLite` package needs nothing new. No new capability, node, package or
  provider code. See [Custom fields](docs/entities.md#custom-fields), [Change one custom field in one
  statement](docs/queries.md#change-one-custom-field-in-one-statement) and [Add custom fields to an existing
  table](docs/migrations.md#add-custom-fields-to-an-existing-table).
- Custom fields in queries (ORML-311): `Db.CustomField<T>(fields, name)` filters and orders by a custom field in `Where` (either side of
  `==`, `!=`, `<`, `<=`, `>`, `>=` against a value or a captured variable, `== null`, `!= null`) and in `OrderBy`, `OrderByDescending`,
  `ThenBy` and `ThenByDescending`; `Db.CustomFieldHas(fields, name)` tests that the field is present and not JSON null, and
  `Db.CustomFieldContains(fields, name, value)` that a string-list field holds the value. `T` is `string`, `bool`, `int`, `long`,
  `decimal`, `double`, `Guid`, `DateOnly` or `DateTimeOffset` (or the nullable form), compared as its type is (text in byte order,
  a moment by the instant); a range over a `string`, a `Guid` or a `bool` is written with `CompareOrdinal` or `CompareTo` against
  zero. An absent key, a JSON `null` and a value of another JSON kind are SQL `NULL` on both providers: never a match, `== null`
  matches them, an order puts them last, and no stored value makes a query fail. The field name is a quoted literal checked
  against its grammar (the text of a custom-field index expression, so an index can serve the query), the value is always a bound
  parameter in its canonical text, and a marker anywhere but the `Where` predicate and the order keys of a `Query<T>` is a
  `NotSupportedException` naming it. New diagnostic `ORMLITE060` (a `T` outside the comparable nine, or a constant name outside the
  grammar, at a call). **Provider authors:** `INodeVisitor` and `StandardSerializer` gain two arms, `Visit(CustomFieldRead)` and
  `Visit(CustomFieldOperand)`, for two new public nodes (and the public enum `CustomFieldKind`); on `INodeVisitor` both have a
  default body that refuses with a `NotSupportedException` naming the node and the visitor, and on `StandardSerializer` both are
  `virtual` with the same refusal, so a visitor or a serializer written outside this repository compiles and loads without implementing
  either (the policy is the entry "Every member added to `INodeVisitor` since 0.1.0 has a default body" under Added). The SQLite provider registers two more connection functions, `orm_json_field` and
  `orm_json_instant`. No new capability, no schema change. See [Filter and order on a custom
  field](docs/queries.md#filter-and-order-on-a-custom-field). Known limit: a `decimal` custom field with more than about 15 to 17
  significant digits is compared exactly on PostgreSQL and as an IEEE double on SQLite (a query only; the stored value and
  `Get<decimal>` are exact on both).
- Index a custom field in a migration (ORML-312): `IndexTerm.CustomFieldOf<T>(entity, name, descending = false)` is an index term over
  one custom field of an entity, written as the read `Db.CustomField<T>` writes for that name and type (the same node, so the index
  expression equals the query's text on both providers and the index can serve the query; the name is a checked quoted literal).
  `CreateIndex`, `CreateUniqueIndex` and the multi-term overloads take it unchanged (no new `MigrationBuilder` member), the derived
  inverse is `DropIndex`, and the term's identity (`:cf:kind:length:name`) is part of the index-set hash and of reconcile. `T` is
  one of the nine comparable types or its nullable form: text, number and boolean fields are indexed on both providers; a
  `DateTimeOffset` field is indexed on SQLite and refused by name on PostgreSQL before any statement (`TypedJsonKeyIndex`, and
  `ORMLITE016` at the call). `NullsFirst` and `NullsLast` are written on PostgreSQL and refused on SQLite (`IndexNullsOrdering`);
  `Lower` and `Collate` are refused. A bad name is an `ArgumentException` (`ORMLITE060` at a constant), a type outside the nine a
  `NotSupportedException` (`ORMLITE060`), an entity without a custom-fields column an `ArgumentException`. No new capability, no new
  public member takes SQL text; `IndexTerm` gains the read-only `CustomFieldName`. Known limit: on SQLite a `decimal` custom field
  is indexed as an IEEE double, as the query compares it. After review: an entity descriptor that names the `CustomFields.Writer` on
  two columns is an `ArgumentException` naming both (it took the first one before), `ORMLITE060` at `IndexTerm.CustomFieldOf` and
  `Db.CustomField*` no longer fires for a consumer type that reuses the library's full names, its message at `CustomFieldOf` no
  longer points at `Db.CustomFieldContains`/`Db.CustomFieldHas`, and the refusal of `Lower`/`Collate` names the property. Known
  limits, kept: the rule "an instant needs `TypedJsonKeyIndex`" is written three times (analyzer, `CustomFieldKinds`, DDL check)
  because the generator cannot reference the runtime, and unit tests pin each side over the nine types; `IndexTerm.CustomFieldName`
  has an `internal init` that does not validate (only code inside the assembly or an `InternalsVisibleTo` friend can set it, and
  a term missing its kind fails with `InvalidOperationException` at `ToNode`, as the node constructor would refuse it).
  See [Index a custom field](docs/migrations.md#index-a-custom-field).
- Conditional constraint DDL in migrations: `MigrationBuilder.AddForeignKeyWithActions(..., ifNotExists: true)` (and `AddCompositeForeignKey`) adds a key only when
  the table holds no constraint of that name (of any kind; the match is the name alone). `DropForeignKeyGuarded(name,
  table, ifExists)` is the guarded drop of foreign keys only (`DropForeignKey(name, table)` stays the one member of its
  name), and the new `DropConstraint(table, name, ifExists)` drops a named constraint of any kind; an absent one is no
  error with `ifExists` (ORML-277). The decision is the library's own catalogue read, never statement text: PostgreSQL reads
  `pg_constraint` inside the migration's transaction when the operation is planned (the PostgreSQL migration unit now reads
  for a guarded add as it already did for `AlterColumn`), SQLite reads the stored table text and rebuilds the table only
  when it has something to change. `ifNotExists` is the last optional parameter of the two long members, `AddForeignKeyWithActions` and
  `AddCompositeForeignKey` (the five-string `AddForeignKey` is unchanged), and `DropForeignKey(name, table)` is unchanged and strict apart from the kind check below. New nodes:
  `DropConstraint`, and the `AddForeignKey.IfNotExists` and `DropForeignKey.IfExists` init properties (default false, so
  every existing node and call is as it was). New catalogue types `CatalogConstraint` and `CatalogConstraintKind`
  (`PrimaryKey`, `ForeignKey`, `Unique`, `Check`) and the lookup `ISchemaCatalog.ConstraintAsync(table, name)`: null when the
  table has no such constraint, the table is absent, or the constraint is of a kind the catalogue does not model (PostgreSQL
  also reports `Exclusion`, `ConstraintTrigger` and, from version 18, `NotNull`); SQLite sees constraints written with a name, at the table level or
  inline on a column (`CONSTRAINT n ...`), so an unnamed one and the primary key `CreateTable` writes there read as absent. On SQLite a
  named table-level primary key is dropped by the rebuild and a `WITHOUT ROWID` table's primary key is refused by name. The
  guarded add has no static statement and `Render` refuses it by name. The guarded add is classified unknown, not reversible:
  no `Down` is derived for it, because a rollback must not drop a key the migration did not create, so a migration holding
  one writes its own `Down` or is `Irreversible`; the two drops are lossy. A constraint name over the provider's identifier
  limit is refused by name for every drop form, the two-argument `DropForeignKey` included (the server would cut it to 63
  bytes and drop the constraint of the cut name, of any kind), and a drop of a constraint of the
  library's own tables (`schema_migrations`, SQLite's `orm_object_markers`) is refused with
  `LibraryOwnedObjectException`, on the same provider-id key as the other refusals of the owned-name rule. No new capability: the guarded add asks for
  `AlterConstraint` and `CatalogGuard`, the drops for `AlterConstraint`; `ORMLITE016` reports a constant `ifNotExists: true`
  for a provider whose manifest says `CatalogGuard=None`, and `DropConstraint` is listed as lossy for `ORMLITE017`. See
  [Conditional constraints](docs/migrations.md#conditional-constraints-add-if-absent-drop-if-present).
- Name-based predicates and values for migration operations: `ColumnValue` (a column, a typed literal of text, integer,
  decimal, flag, uuid or moment, the null literal, `Now()`, `Lower`, `Length`, `Coalesce`, and a JSON member read with
  `JsonKeyValue`) and `ColumnPredicate` (the six comparisons of two terms, `IsNull`, `IsNotNull`, `In`, `And`, `Or`,
  `Not`, the operators `&`, `|` and `!`, and `Always()`), both immutable and made by their factories only, so no member takes
  statement text or a node and a caller's text reaches the statement as a typed literal or a quoted name (ORML-280). A bad
  argument is refused at the call by name (a null or defective name or text, the null literal in a comparison or a list,
  an empty `In`, a `Coalesce` of fewer than two terms, an empty `And` or `Or`, a `JsonKey` that was never constructed, an
  undefined `JsonValueOrder`). `IndexCondition` gains `ToPredicate()` and an implicit conversion to `ColumnPredicate`;
  `IndexCondition.ToNode()` is unchanged. One new node, `DecimalLit` (an exact decimal written as a number on PostgreSQL and
  as its exact text on SQLite, requiring `ExactDecimal`), one new `Fn` member, `Length` (appended last), and
  `INodeVisitor.Visit(DecimalLit)` (with a default body that refuses by name, so a type that implements `INodeVisitor` directly
  still compiles; listed again under Changed). On SQLite a comparison that carries a decimal literal compares the text of both sides under the decimal
  collation, so it decides as PostgreSQL does for number operands, and a JSON number read that meets a decimal literal is
  compared as the exact text of the member, not as a double, at any depth below a node that carries the decimal (inside
  `Coalesce` or any other function too); the collation orders number texts of any length by value, and with an exponent
  up to 10^17 (one above it counts as 10^17 and one below -10^17 as -10^17, so two texts that differ only past that
  bound compare equal or by their digits, and the JSON reader never hands over such an exponent; only a text that is no
  number is ordered as text, and that fallback is not transitive when such texts meet numbers, so ordering a column that
  mixes them is undefined until ORML-504 lands), and a JSON string member is read as a number where PostgreSQL reads it
  into `numeric` (at most 131072 digits before the point and 16383 after it, leading zeros of the digits before the
  point not counted and zeros after it counted, the same limits for the `0x`, `0o` and `0b` spellings) and as a missing
  value where it does not, so both providers pick the same rows (`IsNull` over a `NaN` member is true on SQLite and
  false on PostgreSQL). `ORMLITE016` reports `ColumnValue.Decimal` and `ColumnValue.JsonKeyValue` for a provider whose
  manifest says `None`; no capability was added.
- Connection admission queue, on by default (ORML-142): before the library opens a connection it waits in a first-in
  first-out queue until the pool has one to spare. The queue never rejects a caller and has no length limit, timeout or
  priority; the caller's cancellation is the only way out, a unit of work or a stream keeps its place until it ends, and
  the Ops lane and an exclusive scope's connection are never queued. Settings `OrmLite:Admission:Request:MaxActive` and
  `OrmLite:Admission:Background:MaxActive` (`OrmLite__Admission__Request__MaxActive` in the environment, a JSON file and
  `OrmLiteOptions.Admission.Request.MaxActive` in code) set a limit per lane; a value below 1 is refused at
  `OrmLite.OpenAsync` by its key. Defaults: SQLite one connection per database, shared by the Request and Background
  lanes and every context of that database; PostgreSQL the pool's `Maximum Pool Size` (100 when the connection string names
  none, no limit when `Pooling` is off); another provider no limit unless its factory states one through the new default
  members `IProviderFactory.DefaultMaxActive(DbDataSource)` and `IProviderFactory.AdmissionPerDatabase`. The one visible
  change: a caller that finds the PostgreSQL pool full now waits in order instead of getting the driver's pool-exhausted
  error after the connection `Timeout`, so overload shows as latency and the host must pass request-scoped tokens; and on
  SQLite a flow that holds a connection and asks for a second one on the same context waits until its token is cancelled.
  The flow that holds the SQLite writer gate is admitted without waiting, so its lease parallelism can exceed the limit.
- Set-based data operations in migrations (ORML-284): `MigrationBuilder.UpdateData(table, set, where)` changes, in one
  statement of the migration's unit, the rows a `ColumnPredicate` is true for, setting each column of `set` (a list of the
  new `ColumnAssignment.Set(column, ColumnValue)`) to a `ColumnValue` term that reads the row as it was before the
  statement, and the new member `DeleteDataWhere(table, where)` (a name of its own: `DeleteData` stays the one member of version 0.1.0) deletes the rows a `ColumnPredicate` is true for. The condition
  is required (there is no overload without it, and a null one is an `ArgumentNullException`); touching every row is the
  explicit `ColumnPredicate.Always()`, written `WHERE true`. The column-and-values `DeleteData` and `InsertData` are
  unchanged. A row for which the condition is NULL is left alone, a statement that matches no row is a no-op, a column is
  assigned once (a repeat is refused at the call, and SQLite refuses `a` and `A` as one column before the unit begins), and
  every bad argument (a null, empty or blank name, a NUL character or lone surrogate, a null or empty set, a null element, a
  null value) is refused at the call by name before any operation is recorded. Values are typed literals and no public member
  takes statement text. Both are lossy with no derived inverse (`MigrationScan` lists `UpdateData` and `DeleteDataWhere`; `DeleteData` was listed),
  and each is one `StatementEvent` of the unit with the rows matched in `RowsAffected`; a failure rolls the unit back and
  records no version. New nodes `UpdateData` and `DeleteDataWhere` (a non-nullable filter slot), admitted by the typed
  statement executor as write nodes; a table of the library (`schema_migrations`, SQLite's
  `orm_object_markers`) is refused with `LibraryOwnedObjectException` before any statement for either op (one shared rule
  that a later set-based write adds an arm to), and on PostgreSQL a table, SET column or read column over 63 bytes is
  refused by name. No new capability. See [Change or remove rows by condition](docs/migrations.md#change-or-remove-rows-by-condition).
- Insert from a select in migrations (ORML-285): `MigrationBuilder.InsertSelect(table, columns, source, conflictKey = null)` inserts,
  in one statement of the migration's unit, the rows of a select written by table and column name, so a historical migration can
  backfill one table from others without an entity class. The new immutable `SelectSource` builds the select: `From(table, alias)`,
  `InnerJoin` and `LeftJoin(table, alias, on)` (the condition is a `ColumnPredicate`, so a left join can also test the joined
  side), `Select(terms)` (given once; its terms fill the target columns by position), `Where(predicate)` and `Distinct()` (each at
  most once). Aliases are mandatory, plain names that are not reserved words and are unique ignoring ASCII case (the one name the
  statement writes unquoted). `ColumnValue.Column(source, name)` is a column qualified by an alias, and `ColumnValue.NewUuid()` is a
  new random uuid for every row, as canonical lower-case text (PostgreSQL `gen_random_uuid()`; SQLite, which has no uuid function,
  builds a version-4 text from its core functions); the new `Capability.GeneratedUuid`, appended to the enum, is Native on
  PostgreSQL and Emulated on SQLite, a provider that states `None` refuses the term by name before any statement, and `ORMLITE016`
  reports `ColumnValue.NewUuid` for it. With a conflict key a row whose key exists is skipped (`ON CONFLICT (...) DO NOTHING`, which
  needs `Upsert`; SQLite gets the always-true filter its grammar needs after a select); without one a duplicate is the
  engine's error. The library writes no cast: a value the engine refuses fails the unit with the engine's error (PostgreSQL
  reads an untyped literal as text under DISTINCT, so a uuid, a moment or the null literal into a column of another type is refused
  there; SQLite stores a mismatch by affinity), and a named identity column takes the projected value without advancing the
  PostgreSQL sequence. Every bad argument is refused at the call by name before any operation is recorded, a library table
  (`schema_migrations`, SQLite's `orm_object_markers`) is refused as a target with `LibraryOwnedObjectException` (one
  more arm of ORML-284's shared rule; a library table may be a source), a name over 63 bytes is refused by kind on PostgreSQL and
  SQLite refuses target columns or a key that name `a` and `A`. The op is unknown with no derived inverse (`MigrationScan` lists
  `InsertSelect`), its statement event carries the rows inserted in `RowsAffected`, and a failure rolls the unit back and records no
  version. New nodes `InsertSelect` (over the existing `Select`) and `NewUuid`, the `Select.Distinct` init property (default false: no existing
  text changes), and the nodes are admitted by the typed statement executor as a write. See
  [Insert rows from a select](docs/migrations.md#insert-rows-from-a-select).
- Exclusive maintenance scope: `OrmContext.Maintenance.AcquireExclusiveAsync(ExclusiveRequest? request = null,
  CancellationToken ct = default)` returns an `ExclusiveScope : IAsyncDisposable` that holds the database for
  administrative work (ORML-141). The call waits for every leased connection of that database in this process to be
  given back; once the database's gate is raised (on PostgreSQL after the cross-process lock is granted) every caller that
  comes after it waits at the gate until the scope is disposed or its own token is cancelled, and the scope's
  `Maintenance` runs the five maintenance commands on the scope's own connection without entering the gate or the writer
  gate, one at a time (a call made while another runs waits for it; `DisposeAsync` waits for the running call, and a
  call after the disposal began throws `ObjectDisposedException`; await scope calls from a context that runs
  continuations, and do not wait for the scope from a diagnostics sink). `ExclusiveRequest.Timeout` bounds the
  acquisition only (positive, at most `uint.MaxValue - 1` milliseconds; null waits for the token): when it passes the
  call throws `TimeoutException`, when the token is cancelled `OperationCanceledException`, and a failed acquisition
  gives back everything it took, with a bounded clean-up that never replaces the original exception. On PostgreSQL the
  scope runs on a session of its own that is never pooled and also holds `pg_advisory_lock` on a reserved key
  (`5715715867062846284`, which `AdvisorySessionLocks` users must not pick), so another process's acquisition waits and
  no lock can outlive the scope. On SQLite a flow that holds the writer gate is let through a raised gate until the
  grant, so units of work that wait for that gate can finish. Not excluded: other SQLite processes, ordinary queries of
  other PostgreSQL processes, direct clients and the migration runner's own lock.
  Always pass a `Timeout` or a token: a flow that holds one connection and opens a second while an acquisition is pending
  (a migration run, a read inside an open unit of work or stream) waits for the acquirer. On PostgreSQL, data sources
  of a connection string that gives a host but neither Username nor Database share one gate, one registry entry per host
  and port (ORML-374). New capability
  `ExclusiveMaintenance` (PostgreSQL and SQLite Native, appended to `Capability`), new `MaintenanceOperation.Exclusive` that
  tags the enter and exit events, and four default members so that existing providers and factories keep compiling:
  `ISqlProvider.DatabaseKeyOf`, `IMaintenanceProvider.RenderExclusiveEnter` and `RenderExclusiveExit`, and
  `IProviderFactory.CreateExclusiveDataSource` (a factory returns a data source whose connections end their session when
  closed; PostgreSQL does, SQLite keeps the default). Every leased connection (an ordinary open, a streamed read and a
  schema-metadata open) now passes a per-database gate before it opens; a context that never acquires behaves as before.
- Table rename and sequences in migrations: `MigrationBuilder.RenameTable(from, to)`, `CreateSequence(name, start = 1,
  increment = 1, ifNotExists = true)` and `DropSequence(name, ifExists = true)` (ORML-287). New nodes `RenameTable`,
  `CreateSequence` and `DropSequence` on `INodeVisitor` (each has a default body that refuses by name, so a visitor that
  implements the interface directly needs no change; `StandardSerializer` writes them) and a new capability, `Sequence`, appended last to `Capability`
  (PostgreSQL Native, SQLite Emulated since ORML-173 above; before it, a migration that holds a sequence was refused by name before any statement of any
  pending version runs, and `ORMLITE016` reports the call for a provider whose manifest says `None`). `RenameTable` is
  native on both providers and keeps rows, indexes, foreign keys and views. The derived Down of a rename is the
  reverse rename and of a `CreateSequence` a `DropSequence`; a `DropSequence` is lossy. An increment of zero is refused
  by the builder; start and increment are the only sequence options, and the engine's own sign rules are documented,
  not copied. The new table name and the sequence name are checked against the identifier limit.
- SQLite markers follow their object, and a `Script` is refused when its members cannot be planned from one state
  (ORML-386). `RenameTable` moves every marker the library keeps for the table (the marker of each
  column) to the new name in the same unit, and `RenameColumn` moves the marker of the column it renames, so removing the
  soft-delete column for the new name works, `DropColumn` of a renamed soft column cleans its marker, and a table or a
  column later created under the old name no longer loses its own `deleted_at`. A marker is matched as SQLite compares a
  name (ASCII letters folded; `é` and `É` stay two tables), whichever case its writer used; of two rows that fold to one
  key the newest moves and the others go; a stale marker under the target name is forgotten, not adopted; a key that a
  table with a dot in its name could own is refused with `NotSupportedException`, with every marker as it was. A `Script`
  on SQLite is refused at validation when an earlier member writes a family of state (tables and columns, indexes,
  triggers and views, markers, rows) that a later member's plan reads, with a `NotSupportedException` naming the members
  and the family, before any statement of any pending
  version; add each as an operation of its own (PostgreSQL is unchanged). **Behaviour change:** a SQLite `Script` with
  overlapping members, for example `[AddColumn, AddColumn]` on one table, is now refused where it applied before and was
  silently wrong beside a rebuilding member; no `MigrationBuilder` method emits a `Script`. The rename reads the schema
  once.
- `OrmContext` and `UnitOfWork` run a typed statement (ORML-290): `ExecuteAsync` (the affected rows), `ScalarAsync<T>` and
  `RowsAsync` each over a `Node` and over a `Statement` the library compiled (`StatementCompiler.Compile` and every
  `Query<T>.Compile...` call, `CompilePurge` included), with a `CancellationToken`. None takes text. The root must be a
  `Select`, `Insert`, `Update`, `Delete`, `InsertData` or `DeleteData` and is otherwise refused by name. Every node of the
  tree must be a data node of the Runtime: a node of another assembly (a node of your own, a provider's `Pg...` or
  `Sqlite...` node), a schema, script, session-lock or maintenance node, and verbatim text (`RawSql`, `BareLit`)
  are refused wherever they stand, and a name the serializer writes unquoted (a bare name, `Param.Alias`,
  `NamedParam.Parameter`) must be a plain name, and a bare name must not be a reserved word. `Select.Joins` takes joins only.
  The kind of a statement is the kind of its whole tree: a data-modifying common table under a `Select` makes it a write
  (refused on a context from `ForReads()`), and a row lock or a named lock anywhere needs the primary database. A null
  where a node or a name is required is refused by owner and member. A `Statement` that the library did not compile for the provider (built by
  hand, edited with `with`, compiled from text, from a schema statement or from a tree that is refused, compiled for
  the other provider, or compiled by a provider that is not one of the library's own) is refused; a committed unit and a write on a context from `ForReads()` are refused; and a
  capability the provider lacks raises `CapabilityNotSupportedException`, all before a command. In a unit the statement
  joins the unit's connection and transaction; on a context it runs on its own connection under the current `DbLane`
  with the diagnostics, redaction and constraint translation of every statement. A raw tree adds no soft-delete, variant
  or tenant filter and runs no subscriber. `Statement` gains an internal run-stamp, the dialect of the library's own
  provider that compiled it, that the compiler alone sets for a tree that passes these rules, so `with` on a `Statement`
  no longer carries it, and a provider you implement yourself compiles no runnable `Statement` whatever `Id` it reports
  (ORML-378); the `Parameters` of a compiled `Statement` are a read-only copy. `StatementExecutor` also refuses a write on a replica and
  takes the writer gate for a write through its read terminals. docs/queries.md, "Run a typed statement"; demo chapter
  17m.
- Table and column comments as a typed migration op: `MigrationBuilder.SetTableComment(table, comment)` and
  `SetColumnComment(table, column, comment)`, each with an overload that takes a `PriorComment` (`PriorComment.Absent`, or
  `PriorComment.Was(text)`, passed as `previous`), set or replace the comment the database keeps; a `null` comment removes it
  (ORML-283). The text is a value, never statement text. An empty text is refused by name at the call (parameters `comment`,
  `previous`, `table`, `column`) and, for a hand-built `SetComment` node (fields `Text`, `Prior`, `Table`, `Column`), by
  `DdlCompiler.Validate`, `Render` and `Compile`; `Add(Node)` checks nothing. A table or column name longer than the provider keeps
  is refused as well, by those three. The comment of a view's or a materialized view's column is accepted, the table comment of
  a view is refused by the server. New node `SetComment` and capability `ObjectComment` (PostgreSQL Native, SQLite None: a comment op is refused with
  `CapabilityNotSupportedException` before any migration statement, so a migration that must run on both guards the call
  with `Capabilities.Of(Capability.ObjectComment)`; a project that lists SQLite in `OrmLiteProviders` fails to build at the
  call with ORMLITE016 unless the call is under `#pragma warning disable ORMLITE016`). Without a prior the op is
  classified `Unknown` and has no derived `Down`; with one it is reversible and its inverse restores the prior state. `ISchemaCatalog` gains `TableCommentAsync` and `ColumnCommentAsync`
  as default members that refuse with a `NotSupportedException` (a catalog written before comments must forward them
  instead of answering `null`); the PostgreSQL catalog reads the stored text and the SQLite catalog answers `null`. A
  visitor that implements `INodeVisitor` directly needs no change for `Visit(SetComment)`, which has a default body that refuses
  by name; `StandardSerializer` refuses the
  node unlowered, and PostgreSQL lowers it to its `COMMENT ON` statement. Commenting the `deleted_at` column of a
  `[SoftDelete]` table replaces the library's marker, so the soft-delete migration's `Down` then leaves the column in
  place; the docs say so.
- Referential actions and column lists on foreign keys (ORML-278; the names are ORML-379's). Two members join the
  five-string `AddForeignKey` of 0.1.0, which is unchanged and stays the only member of that name:
  `AddForeignKeyWithActions(name, table, column, refTable, refColumn, onDelete, onUpdate)` takes optional `ReferentialAction?`
  values, and `AddCompositeForeignKey(name, table, columns, refTable, refColumns, onDelete, onUpdate)` takes
  `IReadOnlyList<string>` for a key over one or more columns. An action left out is not written, so the database's default
  applies. A null list, a null element, an empty list, lists of different lengths and an action that is not a
  `ReferentialAction` are refused by name before any operation is added, and a refusal names the member that was called. The
  derived inverse of an unguarded add stays `DropForeignKey`, and no call that compiled before binds differently: the
  method group `b.AddForeignKey` infers `Func<string, string, string, string, string, MigrationBuilder>` and
  `GetMethod("AddForeignKey")` with the name alone
  finds one method, as in 0.1.0. The `AddForeignKey` node now requires the `AlterConstraint`
  capability, as `DropForeignKey` and `ConvertForeignKeyAction` already did: a provider that does not state `AlterConstraint`
  (neither shipped provider does that; PostgreSQL has it natively and SQLite emulates it) now refuses the foreign key add by
  name before any statement of the unit, where it used to render it.
- Expression index terms and inverted indexes (ORML-289): `IndexTerm.JsonKeyOf(column, key, order)` indexes one member of
  a JSON document column as the same read the query layer writes for a literal key (Text, Number or Boolean order),
  and `IndexMethod` with `InvertedOperatorClass` (`JsonPathContainment`, `TrigramText`) gives `CreateIndex` an inverted
  index: `MigrationBuilder.CreateIndex(name, table, IndexMethod, IndexTerm first, params IndexTerm[] rest)`, `CreateIndex.Method` (an init
  property), a GIN index on PostgreSQL (`jsonb_path_ops`, or `gin_trgm_ops` with the pg_trgm extension). Two new
  capabilities: `InvertedIndex` (PostgreSQL Native, SQLite None, refused by name before any statement and by
  `ORMLITE016`) and `TypedJsonKeyIndex` (PostgreSQL None, SQLite Emulated: a Number or Boolean JSON-key term is refused
  by name on PostgreSQL, whose index expressions cannot hold the validity-guarded read). The key is always a quoted
  literal; the identity of a JSON term carries the key's length. One new overload at
  `[OverloadResolutionPriority(-1)]`, no existing signature changes: from C# 13 no call binds differently; a project
  pinned to `LangVersion` 12 or lower must not pass the literal `default` as the third argument followed by an index term
  (CS0121). On SQLite the index calls the library's connection functions, so another tool cannot write the table. A unique
  inverted `CreateIndex` node and the JSON path class over a term that reads text are refused by name before any
  statement (ORML-411); `IndexTerm.Identity` escapes the separators in a column, collation or JSON key, so no two
  different terms share an identity (ORML-410; an identity without such characters is unchanged).
- **Breaking for a caller of the unreleased method overload with no term (ORML-412, S9):** `CreateIndex(name, table, IndexMethod)` with
  no term compiled and threw an `ArgumentException` at run time, so no caller can have worked. The overload now takes the first
  term and the rest, `CreateIndex(name, table, IndexMethod, IndexTerm first, params IndexTerm[] rest)`, and a call with no term does
  not compile (CS1503, or CS7036; never an ambiguity and never another overload). Pass at least one term; a caller that holds an
  array passes `terms[0], terms[1..]`. The overload is not in 0.1.0, so no released caller breaks, and `[OverloadResolutionPriority(-1)]`
  stays: from C# 13 no call that bound before binds differently, and a project pinned to `LangVersion` 12 or lower still must
  not pass the literal `default` as the method followed by a term (CS0121). See [migrations](docs/migrations.md#index-a-json-key-or-search-inside-a-document).
- **Breaking for a provider that builds its own `CapabilitySet` (ORML-412, S7):** `CapabilitySet.Everything(level = Native)` and
  `CapabilitySet.Nothing()` are removed, with no shim. They gave a provider a silent `Native` default for every capability, so a
  capability added later was inherited without a decision. The one way to build a set is now `CapabilitySet.Declare(params
  (Capability, Support)[] levels)`, which refuses a declaration that leaves a capability out, naming each one, and a duplicate or
  an undefined `Capability` or `Support`; `WithMaxIdentifierBytes`, `Of` and `Manifest` are unchanged and `With` now refuses an undefined `Capability` or
  `Support` as `Declare` does. The two shipped providers now state every capability, one per line, at the levels they had (their manifests are byte-identical). Before:
  `CapabilitySet.Everything().With(Capability.Upsert, Support.None)`. After: `CapabilitySet.Declare((Capability.PartialIndex,
  Support.Native), ..., (Capability.Upsert, Support.None), ..., (Capability.GeneratedUuid, Support.Native))`, every capability
  once; do not generate the list from `Enum.GetValues<Capability>()`, which restores the silent default. 0.1.0 has both removed
  methods, so a provider recompiled against this release fails to compile, and one compiled against 0.1.0 and not recompiled
  fails with a `MissingMethodException` when its set is built; a declaration that leaves a capability out fails at construction
  (the provider's type initialization), naming each one. See [providers](docs/providers.md#declare-the-capabilities-of-a-provider-you-write).
- `ORMLITE063`, a new warning (ORML-412, S2): a call that passes an argument that is not a constant to a member whose capability
  need depends on it is no longer silent when a provider named in `OrmLiteProviders` states `None` for a capability the argument could
  need. JSON gives no order guarantee, so a `JsonKeyOf` `order` that is a variable, a parameter or a cast could be a Number or a Boolean,
  which PostgreSQL refuses by name at run time; the same report covers an `AddColumn` `type` (`JsonDocument`, `ExactDecimal`), the
  `ifNotExists` of `AddForeignKeyWithActions`, `AddCompositeForeignKey`, `AddUniqueConstraint` and `AddCheckConstraint` (`CatalogGuard`) and a `CustomFieldOf<T>` whose `T` is a
  type parameter of the caller without a reference-type constraint (`TypedJsonKeyIndex`). `ORMLITE016` stays an error and is raised only for what a constant says; a constant
  Text order, an omitted argument and a method group are silent. With the two shipped providers only PostgreSQL warns, and only for a non-constant `JsonKeyOf` order or a
  `CustomFieldOf<T>` whose `T` is a type parameter of the caller without a reference-type constraint (both need `TypedJsonKeyIndex`, which PostgreSQL
  states as None); a project
  that builds with warnings as errors and passes either now sees it: pass a constant or a closed type, or guard the call and suppress
  `ORMLITE063` around it. See [generator diagnostics](docs/generator-diagnostics.md#provider-capabilities).
- The public surface of `StandardSerializer` is unchanged against 0.1.0 (ORML-412, S3): the inverted index of the unreleased ORML-289 work
  had added two `protected virtual` members, `WriteIndexAccess` and `WriteIndexTerms`, to the public abstract class, and a consumer
  subclass that declared a member of the same name would have hidden them (CS0114). They are replaced by one `internal virtual`
  `WriteIndexMethodAndTerms`, overridden by the PostgreSQL serializer through the existing friend grant of the Sql assembly. Neither
  hook was in 0.1.0, so no released caller is affected, and the text of every index, ordered or inverted, is unchanged.
- `MigrationBuilder.AlterColumn(table, column, change)` changes the type, the default and the nullability of one
  existing column in one operation (ORML-282). A `ColumnAlteration` states `ChangeType(from, to)`, `SetDefault`
  (a typed value or a `Defaults` node), `DropDefault`, `SetNotNull` and `DropNotNull`, each facet once. A type change is
  limited to the conversions both providers perform to one stored value (`Int32` to `Int64`, `Double`, `Decimal` and
  `Text`; `Int64` to `Decimal` and `Text`; `Uuid` to `Text`; a decimal that keeps every fractional digit) and every other
  pair is refused by name before any statement of the run, on every provider; no member takes statement text.
  PostgreSQL writes one `ALTER TABLE`; SQLite rebuilds the table with the stored text of that one column edited, keeps
  rows, indexes, triggers and views, and plans nothing when no stored text changes. The unit fails by name when the live
  column is not the stated type, when `NOT NULL` is set over NULLs (nothing changes), and, on SQLite, for a primary key
  or a generated column. The operation is classified `Unknown` (no derived inverse; `ORMLITE017` counts it) and is
  documented in [migrations](docs/migrations.md#change-a-column). On SQLite a type change that rewrites the stored type is
  refused by name, before any change of the unit, when stored SQL the rebuild keeps as written reads the column (a `CHECK`
  rule, a generated column, an index predicate or key expression, a view, a trigger or a foreign key; a view or trigger
  over the table that holds the word `NATURAL` too, because `NATURAL JOIN` reads every column of the same name without
  spelling it; a bare column or alias spelled `natural` counts, a quoted or bracketed one is not a join word; a name
  written with single quotes, which SQLite accepts in a name position (`t.'a'`, `USING ('a')`, `FROM 't'`, `new.'a'`,
  `UPDATE OF 'a'`, `FOREIGN KEY ('a')`), counts as a name, so a literal equal to the column is refused too), because
  SQLite would read it again under the new type where PostgreSQL refuses the change; stored SQL the library cannot
  read is refused too, and a type change that plans nothing (`Int32` to `Int64`) is not refused by that scan (on SQLite the unit still runs
  the whole-database foreign key check, see below). On SQLite the column
  a call names is the column that is changed or dropped when two columns differ only by the case of a non-ASCII letter (`é`
  and `É`): names are compared as SQLite compares them, the ASCII letters folded and no other letter. A `Script` that
  holds an `AlterColumn` is refused at validation on every provider. New capability `AlterColumn` (PostgreSQL Native,
  SQLite Emulated), a new node `AlterColumn`, and a new member `INodeVisitor.Visit(AlterColumn)` with a default body
  that refuses by name, so a class that implements `INodeVisitor` directly needs no change. A provider outside this repository that runs the generic statement
  planner gets the static check only.
- `AlterColumn` outcomes that depend on the engine are pinned and documented, with no change of behavior (ORML-393). A stale `Int32` `From` over an `Int64` column holding `9007199254740993` runs on SQLite and reads back `9007199254740992`, and PostgreSQL refuses it with the library's own stale-`From` error; stating the real type does not help, since `Int64` to `Double` is refused by the library's own conversion rule (an exact result comes from `Decimal`, `Text` or a copy into a new column). Two literal defaults are pinned: `SetDefault(true)` on a text column is kept by both engines, and `SetDefault("abc")` on an integer column is kept by SQLite and refused by PostgreSQL with SQLSTATE `22P02` (the library checks the kind of a default, not the column type). On SQLite only, a change that plans nothing still runs the whole-database foreign key check, so an unrelated pre-existing violation fails its unit. See [migrations](docs/migrations.md#engine-dependent-value-semantics-of-a-column-change).
- Per-migration options: `MigrationBuilder.LockTimeout(TimeSpan)` and `StatementTimeout(TimeSpan)` (read back as
  `MigrationBuilder.Options`, a `MigrationOptions`) let a migration say how long its unit may wait for a lock and how
  long any one statement may run (ORML-276). The runner applies them to that migration's unit only; a limit that is
  exceeded fails and rolls back the unit and writes no `schema_migrations` row. PostgreSQL sets `lock_timeout` and
  `statement_timeout` for the unit's transaction; SQLite sets the connection's lock wait for the unit and puts it back.
  The statement timeout is also the command timeout of every command of the unit (the runner's, the PostgreSQL
  settings that install the limits, and the SQLite planner's catalog, verification and `foreign_keys` commands), in
  whole seconds rounded up. Zero, negative and unrepresentable values are refused by name, with the migration, before
  any unit runs. New capability `MigrationTimeouts` (PostgreSQL Native, SQLite Emulated), a default member
  `ISqlProvider.BeginMigrationUnitAsync` that refuses by name, a new overload
  `MigrationContribution.Of(version, reversibility, plan, options, down)` next to the unchanged four-parameter `Of`,
  and a `Plan` property on `MigrationContribution` that gives a run a migration's operations and options from one
  invocation of its `Up`. A migration that declares nothing runs exactly as before. A decorating provider must forward
  `BeginMigrationUnitAsync`, or a migration that declares limits is refused on it, unit by unit, after the migrations
  before it have been applied.
  On SQLite the lock timeout alone bounds the wait for the write lock at the start and the end of the unit (the statement
  timeout never governs `BEGIN` and `COMMIT`; a statement timeout declared alone leaves that wait at the connection's
  `Default Timeout`, as for a migration with no options). `MigrationContribution.Nodes` assigned after `Plan` (for example
  `For<T>(...) with { Nodes = ... }`) replaces what runs and drops the `Plan`, so such a contribution runs as it did
  before options existed; a contribution with only a `Plan` derives its revert too.
- Partial indexes on the migration builder: `MigrationBuilder.CreateIndex` and `CreateUniqueIndex` take an array of
  columns or `IndexTerm` values followed by one or more `IndexCondition` values, AND-combined and written as the
  index's `WHERE` on PostgreSQL and SQLite (ORML-279). A unique partial index refuses a duplicate inside the filter and
  accepts one outside it. An empty list of conditions, a condition with no column (including `default(IndexCondition)`)
  and a condition with an undefined `IndexFilterOp` or a text value that holds a NUL character or half of a surrogate
  pair are refused at the call with an `ArgumentException` that names the
  index and the position of the condition, before any statement runs; the derived inverse stays `DropIndex`; a
  provider without `PartialIndex` refuses the operation by name, and the build does too (`ORMLITE016`) when
  `OrmLiteProviders` names such a provider. Four new overloads, no existing signature changes. The new overloads carry
  `[OverloadResolutionPriority(-1)]`, so a call that the earlier overloads can bind, such as two untyped nulls after the
  table name, keeps its binding from C# 13 on (the compiler honours the attribute from there; C# 14 is the default for net10.0); a
  project that pins `LangVersion` to 12 or lower and writes such a call gets the ambiguity error CS0121 and needs a cast
  of the first null to `string` (`(string)null`). Casting it to `string[]` does not help: that call binds the filtered
  overload and throws `ArgumentNullException`. A collection-expression key next to a filter (`["email"]`) is the same
  ambiguity at C# 12 (the collection fits both `string[]` and `IndexTerm[]`); spell the key `new[] { "email" }` or
  `new string[] { "email" }`, as the example in `docs/migrations.md` now does (it was written with the collection
  expression and did not build at `LangVersion` 12; the demo, `demo/PartialIndexDemo.cs`, builds at C# 14 either way and
  uses the same spelling now so that it shows the example that works everywhere). The same collection expression with
  no filter was already CS0121 at C# 12 before these overloads. ORML-356 pins the two-null binding and the binding of every
  spelling of the key at C# 13, and these ambiguities at C# 12, in tests.
- A second test project that runs on Roslyn 4.14 (ORML-356): `tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14`, a Unit-tier
  project with its own CI step, TRX and skip gate (`tests/unit-roslyn14-allowlist.txt`, `tests/unit-roslyn14-witness.txt`).
  The Unit project stays on Roslyn 4.8.0, the minimum compiler of the generator, which ignores
  `[OverloadResolutionPriority]`; the harness holds the tests that need a compiler that honours it (the held two-null
  binding test of ORML-279 now runs there at C# 13, and the same shapes at C# 12 are asserted to be CS0121). No library
  change; test-only dependency `Microsoft.CodeAnalysis.CSharp` 4.14.0, which `scripts/DependencyAudit.cs` covers with the
  other projects of the solution.
- Common table expressions: `Query.AsCte(name)`, `db.Query(cte)` and `WhereIn(column, cte[, selected])` render one
  `WITH name AS (...) SELECT` with distinct parameter slots for the definition and the reader (ORML-115). New nodes
  `With`, `CommonTable` and `UnionAll` on `INodeVisitor` (each has a default body that refuses by name, so a visitor that
  implements the interface directly needs no change; `StandardSerializer` writes them), and `Select.With`. Capability `CommonTableExpression`. A name equal to a
  table the statement reads anywhere (a view `Join` included), two named reads whose names differ only by case,
  `orm_hierarchy` and a name longer than the provider keeps are refused while the query is composed; a write is refused
  when any part of it reads a named read.
- Tree reads: `Query.AncestorsAsync` and `DescendantsAsync` over a nullable parent column, one `WITH RECURSIVE`
  statement each, ordered by depth then key, bounded by `maxDepth` (default 1000; deeper, or a cycle, is refused)
  (ORML-124). A tree read over a query that reads a table named `orm_hierarchy` is refused.
- Row-lock wait policies: `ForUpdate(LockWait.NoWait | LockWait.SkipLocked)` and the same on `ForNoKeyUpdate` render
  `NOWAIT` and `SKIP LOCKED`; capability `RowLockWait`, Native on PostgreSQL and None on SQLite, where the call is
  refused before anything runs (ORML-130).
- `OrmContext.Maintenance` runs simple, database-neutral maintenance commands through the optional
  `IMaintenanceProvider` port ([maintenance](docs/maintenance.md)): `CheckpointAsync`, `VacuumAsync`, `AnalyzeAsync`,
  `ReindexAsync` and `CheckIntegrityAsync`. Each takes the writer gate as an ordinary write does (the integrity check
  reads only), runs one provider-rendered command on an Ops-lane connection with the token and `Timeout` passed to the
  driver, and returns `Completed`, the command's own `Busy` or `IssuesFound`; any error propagates unchanged, and an
  answer the provider does not recognise throws `MaintenanceUnexpectedResponseException`. New capabilities
  `Checkpoint` and `IntegrityCheck` (SQLite only), `Vacuum`, `Analyze` and `Reindex` (both providers). Diagnostics report
  maintenance commands as `StatementKind.Maintenance` with `StatementEvent.Operation` naming the operation. The
  [Checkpoint guide](docs/maintenance.md#checkpoint) links to the runnable demo. On SQLite a table-scope `AnalyzeAsync`
  and `ReindexAsync` first check, in one write transaction with the statement, that the table exists in the catalog (the
  new default-bodied `IMaintenanceProvider.BeginTableScopeAsync`); a missing name, an index name or an eponymous virtual
  table fails with "no such table", a broken view, an absent module or a denied read still analyze, and the check is not
  a diagnostics event (ORML-155, ORML-364, ORML-365, ORML-366).
- Typed pool and session options on `OrmLiteOptions`: `MaxPoolSize`, `MinPoolSize`, `ApplicationName` and
  `CommandTimeoutSeconds`, bound from settings, the environment and JSON like the existing keys and applied by the
  provider to the data source it creates (ORML-275). PostgreSQL maps them to `Maximum Pool Size`, `Minimum Pool Size`,
  `Application Name` and `Command Timeout`; SQLite honours `CommandTimeoutSeconds` (its busy wait, and the Default
  Timeout of the connection) and refuses the other three by name. A value the connection string also carries, a maximum
  below 1, a minimum above the maximum or below 0, a negative timeout, a blank application name, pool sizes with
  pooling off and, on SQLite, a timeout below 1 or one beside `BusyTimeoutSeconds` are refused by option name before any
  connection opens. Each lane of a context still has its own pool, so two option sets give independent pools of their
  own sizes. See [Configure the connection](docs/configuration.md#pool-and-timeout-options).
- `OrmLite:Url`, a connection URL for both providers (ORML-293): `postgres://user:password@host:port/database?sslmode=...`
  (also `postgresql://`; query options `sslmode`, `schema`, `application_name`, `max_pool_size`, `min_pool_size`,
  `command_timeout`) and `sqlite:file.db?mode=rwc&cache=shared`. The user, password and database are percent-decoded.
  A URL beside `ConnectionString` or a discrete option, an unmapped, empty, repeated or invalid query option, a query
  that holds an `@` (write it `%40`, as a `?` or `#` in a user or password is `%3F` or `%23`), a database name that
  holds a raw `@` (write it `%40`; an unescaped `/` in a password otherwise reads as the start of the database), a query option whose name
  is not a plain name and a URL the provider cannot read are refused by name, and a message never carries the URL, the
  user, the password or a name that is not a plain name; the absolute SQLite form resolves `.` and `..` before the file
  opens. A typed option (`ApplicationName`, the pool sizes, `CommandTimeoutSeconds`) beside the same setting in the URL
  is refused as it is beside a `ConnectionString`. See [Connection URLs](docs/configuration.md#connection-urls).
- `ConstraintViolationException` (`Kind`: `Unique`, `ForeignKey`, `Check`, `NotNull`; `ConstraintName`, `Table`, `Column`;
  the driver's exception as `InnerException`) is thrown by every statement the library writes with, on both providers,
  instead of the driver's own exception for those four kinds (ORML-292). It derives from `DbException` and forwards
  `SqlState`; a graph save keeps its `GraphSaveException` with it as the inner exception. PostgreSQL reports the constraint
  and table (the column for not-null); SQLite reports the kind only, and the three names are null there. New default
  interface member `ISqlProvider.ClassifyConstraintViolation(DbException)`, which a provider that does not implement it
  leaves classifying nothing (a provider that wraps another passes the call on), and the public `PostgresProvider.ConstraintKindOf` and `SqliteProvider.ConstraintKindOf`.
- `MigrationBuilder.DropTrigger(table, name, ifExists = true)` and `DropFunction(name, ifExists = true)` (ORML-288): drop
  a trigger of a table and a function that takes no argument by name, with `IF EXISTS` by default, no `CASCADE` and no
  statement text. Classified `Lossy` with no inverse (`ORMLITE017` names them). New nodes `DropTrigger` and `DropFunction`
  on `INodeVisitor` (each has a default body that refuses by name, so a visitor that implements the interface directly needs
  no change; `StandardSerializer` writes `DropTrigger` and refuses `DropFunction` with `NotSupportedException`, which a provider with a spelling overrides),
  new capability `StoredFunction` (PostgreSQL Native, SQLite None: a `DropFunction` is refused with
  `CapabilityNotSupportedException` before any statement of any pending migration runs, and `ORMLITE016` reports it at
  build time) and the new `LibraryOwnedObjectException`, which a change to a table of the library's own raises (see the entries
  on the library's own tables); no trigger or function name is refused as owned, because the library installs none. SQLite plans a trigger drop against the catalogue and
  drops only a trigger of the main schema that sits on the stated table (names matched as SQLite matches them), so it has no static text. `MigrationBuilder` is now `partial`.
- Shard the rows of one table across SQLite files (ORML-133): `OrmLite.OpenShardedAsync` takes a `ShardLayout` (a set id, a
  routing version, one approved directory and slots `0..N-1`, each a file) and a `ShardBinding` of a generated entity, and
  returns a `ShardedTable<T>` with exactly four keyed operations (`InsertAsync`, `GetAsync(shardKey, id)`,
  `UpdateAsync(shardKey, id, replacement)`, `DeleteAsync(shardKey, id)`) and `MigrateAsync`. A row goes to slot `key % N`
  (never negative; `ShardRouting.SlotOf`) and only that one file is opened; both keys are bound in every statement, so the same
  `Guid` in two files is two rows. There is no query, no keyless call, no fan-out, no row movement and no multi-file write or
  transaction: the type has no such member. `MigrateAsync(ShardMigrationPlan)` creates absent files exclusively, stamps each file
  (set, slot, routing version, slot count) and applies the explicit plan (create the table, add a column, add an index) to every
  file in slot order through the normal migration runner, each file with its own history; every existing file is checked read-only
  first, a rerun is a no-op, and a failure throws `ShardMigrationException` with a per-slot `ShardMigrationReport`
  (`Applied`, `AlreadyCurrent`, `Failed`, `Unknown`, `NotStarted`) and nothing rolled back across files. Every refusal is a
  `ShardingRefusedException` with a `ShardingRefusalKind` (`UnsupportedProvider`, `InvalidLayout`, `UnsupportedMapping`,
  `UnsupportedProfile`, `UnsafeLocation`, `IdentityMismatch`, `UnavailableShard`, `InvalidKey`, `InvalidMigrationPlan`,
  `Disposed`) whose message carries no path, key, parameter or native error. The SQLite provider admits files only on Linux
  (64-bit, glibc, local ext4; arm64, and x64 on a recorded witness): before any SQLite call it checks the directory, the file
  names, links, aliases, sidecars and the identity of each file with `statx` and the mount table, and it checks the path and the
  file's stamp again on every open. Any other host is refused with `UnsupportedProfile` and no file is created; PostgreSQL has no
  sharding and refuses with `UnsupportedProvider` before any connection. The new public types are additive: `IProviderFactory`
  and `ISqlProvider` gained no member, there is no new capability and no new package, and a project that opens one file is
  unchanged. `Neemle.OrmLite.Sqlite` now compiles one `unsafe` call (the metadata-only `statx`, source-generated, NativeAOT and
  trim safe). See [Shard one table across SQLite files](docs/sharding.md) and the demo chapter 17ab.

- Foreign-key observation for the schema diff (ORML-359): new public types `SchemaObservedForeignKey` (name or null, local
  columns, target, actions), `SchemaObservedKeyTarget` (namespace or null, table, columns), `SchemaObservedKeyActions` (delete and
  update action, and whether the key is plain: `MATCH SIMPLE`, not deferrable, validated), the enum
  `SchemaForeignKeyAction` (`NoAction`, `Restrict`, `Cascade`, `SetNull`, `SetDefault`) and the init property
  `SchemaObservedTableFacts.ForeignKeys`. The property is additive: no constructor changes, and a provider that does not set it
  reports it Unknown, so the comparison answers `Incomplete` for such a provider instead of reading a table without keys.
  PostgreSQL reads `pg_constraint`, SQLite reads `pragma_foreign_key_list` and takes a key's name and any `DEFERRABLE` or `MATCH`
  clause from the table's own `CREATE` text. The keys are in no digest, recipe or target identity, so every stored digest and
  artifact stays valid.

- Every member added to `INodeVisitor` since 0.1.0 has a default body (ORML-389, ORML-402). The default refuses with a
  `NotSupportedException` that names the node and the visitor (`With is not supported by MyVisitor: it has no Visit(With);
  implement the member, or forward it to the visitor this one wraps.`), before it writes or visits anything, so a visitor that
  implements `INodeVisitor` directly and was compiled against 0.1.0, the only release, or against any unpublished
  intermediate state, loads, compiles and visits every 0.1.0 node; a later node that such a visitor is handed is refused
  and never skipped. A node held in a slot of a parent is reached through that parent: a `Visit` body that visits only the slots
  it knows does not see a slot added after 0.1.0 to a 0.1.0 node (`ColumnDef.Check` holds a `CheckDef`, `Select.With` a
  `With`), so the later node there is neither refused nor visited, while a body that walks the public `Node.Children()`, which
  0.1.0 already had, sees it and is refused by name.
  A `StandardSerializer` subclass compiled against 0.1.0 loads too, but it is not refused for every later node: `StandardSerializer` writes 15 of the 21 itself in every case and `AddConstraint` unless it has `IfNotExists` (that
  form has no static statement and the base refuses it), `NewUuid`, `DropFunction` and `SetComment` refuse in their own words, and
  only `Visit(CustomFieldRead)` and `Visit(CustomFieldOperand)` refuse with the text above.
  `LeftJoin` is not one of the 21: a visitor handles it through `ILeftJoinNodeVisitor`, which has no default body.
  That covers visitors, walkers and serializer subclasses, not a 0.1.0 binary that constructs or deconstructs a `Select`, a
  `RowLock` or the SQLite provider's `SqliteDropObject`: their primary constructors gained a positional parameter since 0.1.0
  (`Select.With`, `RowLock.Wait`, `SqliteDropObject.Schema`), so such a binary fails with a `MissingMethodException` until it
  is rebuilt (a copy with `with` is not affected).
  The 21 members are `Visit(NewUuid)`, `Visit(DecimalLit)`, `Visit(CustomFieldRead)`, `Visit(CustomFieldOperand)`,
  `Visit(With)`, `Visit(CommonTable)`, `Visit(UnionAll)`, `Visit(UniqueDef)`, `Visit(CheckDef)`, `Visit(DropTrigger)`,
  `Visit(DropFunction)`, `Visit(AddConstraint)`, `Visit(DropConstraint)`, `Visit(InsertSelect)`, `Visit(UpdateData)`,
  `Visit(DeleteDataWhere)`, `Visit(SetComment)`, `Visit(RenameTable)`, `Visit(CreateSequence)`, `Visit(DropSequence)` and
  `Visit(AlterColumn)`. `StandardSerializer.Visit(CustomFieldRead)` and `Visit(CustomFieldOperand)` were `abstract` and are now
  `virtual` with the same refusal, which the PostgreSQL and SQLite serializers still override, so no generated statement
  changes by a byte. Consumer impact: additive (earlier entries of this section that called the addition of one of these
  members a source or binary break are amended); there are no migration notes. A visitor that wraps another must forward
  these members and every later one, or it refuses what the wrapped visitor supports; a unit guard fails a new member that is
  abstract. See [Node visitors and compatibility](docs/providers.md#node-visitors-and-compatibility).

- Row history modes, the first step of ORML-175: the public enum `RowHistoryMode` (`Off`, `Orm`), the init member
  `SoftDeleteAttribute.History`, the build property `OrmLiteRowHistory` and, in the hand-built descriptors, the init member
  `Mode` of `SoftDeletion` (default `Off`), a last optional parameter `Mode` of `SoftDeleteMeta` (default `Off`) and the
  builder member `EntityDescriptor.History(RowHistoryMode)`. The mode of a `[SoftDelete]` entity resolves from
  `History = ...` on the attribute, else from the property (`Off` or `Orm`, without regard to case, white space
  around the name ignored), else `Off`. Only `Off` is available in this release: `Orm` is refused at build with
  `ORMLITE066`, a `History` value that is no constant with `ORMLITE065`, and a property value that is neither name with
  `ORMLITE064`, which the package's build target reports before the value is written to the compiler's configuration file;
  `OrmSchema.Contributions` throws `RowHistoryModeException` (reason `NotAvailable`) for a hand-built descriptor of mode `Orm`.
  A `[SoftDelete]` entity that names no mode gets the warning `ORMLITE067`. The descriptor names a mode only when it is not
  `Off`. See [row history](docs/row-history.md#history-modes), [build properties](docs/build-properties.md#row-history-mode-property)
  and [diagnostics](docs/generator-diagnostics.md#soft-delete).

### Changed

- A `Query<T>` takes its table, columns, soft delete setting and view guard from one registration of the type, so a type
  that is registered again while the query is built cannot mix two registrations (ORML-369).
- A disposed unit of work removes the provider it attached to its connection object, so the connection binding no longer
  keeps the provider and its context alive on a connection that is kept alive (ORML-350). A command keeps its own binding
  for as long as the command object lives, so a driver that holds a command of a write on that connection, as Npgsql can,
  still keeps the provider alive.
- A named lock and an orphan write bind their command to the provider of their own statement, and a statement with no
  classifier clears an earlier binding, so a command object the driver hands out again is not read by the provider of its
  previous use (ORML-348).
- The row history diagnostics (ORML-175): the texts of `ORMLITE064`, `ORMLITE065` and `ORMLITE066` name only `Off` and `Orm`
  (`ORMLITE066` says that only `Off` is available), and `ORMLITE015` has no `[SoftDelete]` clause: a `[SoftDelete]` entity no
  longer needs `RowHistoryTriggers` or `ObjectMarker` (`ObjectMarker` is still needed by views, `LiveOnly` indexes and
  `SoftDeleteColumn` on SQLite). The ids `ORMLITE032` and `ORMLITE033` (the actor setting) are retired and not reused. See
  [diagnostics](docs/generator-diagnostics.md).
- Migrations and rename guards after the removal of the history triggers (ORML-175). On PostgreSQL `RenameTable` no longer
  refuses a table that has history triggers. On SQLite a `RenameTable` inside a `Script` is no longer refused as a blanket
  rule: only the footprint-overlap rule applies to it, as to every other member (the footprint family "row history" is
  gone, so there are four families of state). The foreign-key orphan guard on PostgreSQL no longer requires or verifies
  history triggers on the child of a `SoftDelete` replacement: a soft-delete child with no trigger now passes, any trigger
  on the child table still refuses with `UnverifiedEffects`, and the in-flight check that served the history check is gone.
  The PostgreSQL provider still refuses `No Reset On Close` and `Multiplexing`, and its messages now name session state
  instead of the actor attribution. See [Rename a table](docs/migrations.md#rename-a-table).

- `ORMLITE016` now also reports an operation node created as the argument of `MigrationBuilder.Add` (ORML-408). A call of a
  capability member and a method group of one were reported already; `b.Add(new DropFunction("f"))` was not, so it built and the
  migration was refused at run time. The node is reported at the creation, for the capabilities its type needs whatever its
  arguments are, and only for the node types listed in [Generator diagnostics](docs/generator-diagnostics.md) (`DropFunction`,
  `SetComment`, `AlterColumn` and the sequence, constraint, view, session-lock and reconcile nodes). What an argument
  adds is not read, and a node held in a local, a field or a method result, a node nested in another node, a node created
  outside `Add` and a method group of `Add` are not seen: the run-time refusal remains for each of them. A project that adds such
  a node for a provider that cannot run it on purpose takes the provider out of `OrmLiteProviders` or guards the call and
  suppresses `ORMLITE016` around it.
- A statement tree has two size limits (ORML-377): 1000 levels of depth and 1 000 000 nodes, a node counted every time it
  is written (a shared child on every path, a child a provider writes several times that many times).
  `StatementCompiler.Compile`, `StatementCompiler.RequiredBy` and the `Node` form of the typed-statement members refuse a
  tree over either with an `ArgumentException` that names the limit, before any recursive pass reads it; such a tree used
  to end the process by stack overflow or to cost exponential time. This is a new refusal: it also reaches `Query<T>` (a
  predicate of about a thousand `&&` or `||` terms, a long `Having` chain), a long `And` or `Or` chain of a migration and
  an `InsertData` seed of more than 1 000 000 nodes, some of which compiled before. A database keeps its own limits. See
  [queries](docs/queries.md#run-a-typed-statement).
- The PostgreSQL serializer refuses a `PgExecuteStatement` that stands inside another, directly or through a `PgBlock`,
  with a `NotSupportedException` (ORML-377): each level doubled the quotes of the text under it.
- Names of the members that gained an overload after 0.1.0 (ORML-379). `AddForeignKey`, `DropForeignKey` and `DeleteData` each had
  one member in 0.1.0 and keep exactly that one: the five-string `AddForeignKey`, the two-string `DropForeignKey` and the
  column-and-values `DeleteData` are unchanged, so a method group of `AddForeignKey` and of `DropForeignKey` infers its natural
  delegate type again and a lookup of each of the three by name alone finds one method. The members that were added to those names on `main` after 0.1.0 have names of their own:
  `AddForeignKeyWithActions` and `AddCompositeForeignKey` (ORML-278, ORML-277), `DropForeignKeyGuarded` (ORML-277) and
  `DeleteDataWhere` (ORML-284); parameters, behaviour and nodes are as they were, and a refusal names the member that was called
  (the `DeleteData needs a filter` message of the predicate form now says `DeleteDataWhere`). They were never released under the
  old names, so code written against 0.1.0 sees no change, in source or in binary; a build against `main` between 0.1.0 and this
  change that called them under the old names must edit those calls. `ORMLITE016` and `ORMLITE017` know the new names
  (the three foreign key adds and `DropForeignKeyGuarded` report `AlterConstraint`, as a call and as a method group, and the
  guarded adds also `CatalogGuard` for a constant `true`; `DeleteDataWhere` asks for no capability, as before; a guarded add, a
  drop and a predicate delete are classed as before).
- ORMLITE016 now names `MaterializedView` for a materialized view that a migration creates or drops in a form the build can read (ORML-403): a
  `CreateView`, `ReplaceView`, `CreateViews` or `DropViews` call whose definition is written `new ViewDefinition(...) { Materialized = true }`
  (a literal or a `const` true) or is built with `Query<T>.AsView<TView>` of a `TView` declared `[View(Materialized = true)]`, the elements of
  a params array read one by one, is now a build error for a project that lists a provider whose manifest holds `MaterializedView=None`
  (SQLite), where the run-time refusal was the only one. The remedy is the guard remedy: guard the call and suppress ORMLITE016 around it,
  or take the provider out of OrmLiteProviders. A definition held in a variable, a field or the result of a method, a `with` expression,
  a non-constant `Materialized` and a collection-expression argument are not read and stay refused at run time.
- Dropping, renaming or changing the library's own tables stays permitted and is now documented with its risks (ORML-434, owner
  decision): `DropTable`, `RenameTable`, `DropColumn` and `AlterColumn` of `schema_migrations` and (SQLite)
  `orm_object_markers` are accepted, the constraint operations and the set-based data writes stay refused, and there is no
  setting for the history-table model. [Changing the library's own tables](docs/migrations.md#changing-the-librarys-own-tables)
  states what was measured on a real SQLite file and a real PostgreSQL 19 (an applied migration is applied again after the
  history table is dropped or renamed), what is lost, and that the migration author is responsible. No behaviour changes.
- `Neemle.OrmLite` now depends on Neemle.JsonLite 0.1.1 (was 0.1.0), a bug-fix release (the ignore attribute on an
  override, hidden properties and constructor binding, attribute arguments read safely, planner limits reported as
  `JSONLITE001`, roots collected in declaration order); the nuspec lower bound moves with the pinned version, to 0.1.1
  or higher (ORML-593). What 0.1.0 built and 0.1.1 refuses or changes: a constructor parameter passed by `in`, `ref` or
  `out` is `JSONLITE003`; a custom ignore attribute with `Condition = null` is `JSONLITE004` and the member is kept; a
  constructor with parameters that differ only in case (`Cfg(string id, string ID)`) is `JSONLITE003` (0.1.0 bound both
  to one property); and a `[JsonColumn]` document written by 0.1.1 can differ from 0.1.0 for two shapes (an ignore
  attribute on an override is now honoured, and a base property hidden by a more derived accessible member is left
  out). A consumer with its own direct `Neemle.JsonLite` 0.1.0 reference gets `NU1605` against the packed
  `Neemle.OrmLite`: raise it to 0.1.1 or remove it.
- The two single-column members of `MigrationBuilder` (`AddForeignKey`, the five-string member, and `AddForeignKeyWithActions`) refuse a `null` name,
  table, referenced table, column and referenced column when they are called, as `ArgumentNullException` naming the parameter
  (`name`, `table`, `refTable`, `column`, `refColumn`), before an operation is added; the column-list member already refused a `null`
  element and now refuses a `null` name, table and referenced table the same way (ORML-418, ORML-427). A `null` used to be accepted at the
  call and failed only when the migration ran (`ArgumentException` "ColumnRef.Column is null" through `MigrationRunner`, a
  `NullReferenceException` when the node is rendered directly), so no migration that ran depended on it. No signature changes and no call
  stops compiling: a call with an untyped `null` for the column still binds to the five-string member, which now refuses it.
- Converting a foreign key's delete action (`ForeignKeyActionDdl.Up` and `Down`, `ConvertForeignKeyAction`) refuses by name a key it
  cannot rewrite faithfully, on PostgreSQL and on SQLite, before the key is touched (ORML-433, ORML-426): a key with `MATCH FULL`, a
  `DEFERRABLE` one (either initial mode), a `NOT VALID` one (PostgreSQL) and one whose update action is `SET DEFAULT`. It used to rewrite
  the key from its columns and actions and lose those clauses silently (`MATCH FULL` became `MATCH SIMPLE`, a deferrable key became
  immediate, `SET DEFAULT` became `NO ACTION` on PostgreSQL), and to refuse `SET DEFAULT` on SQLite without naming the key. PostgreSQL
  raises an error naming the key and the table; SQLite raises `NotSupportedException` naming the table, the key and the property.
  A conversion whose delete action is already the target still does nothing. Only a key made outside the library is affected: the
  builder cannot declare these clauses. On PostgreSQL the block now locks the table first, in the branch that rewrites, and reads
  the update action once after the lock (it used to read it three times before the lock), so its text is longer again. No signature,
  node or type changes. `ForeignKeyActionDdl.Up` and `Down` keep their `onUpdate` parameter, and `ConvertForeignKeyAction.OnUpdate`
  its member: both are validated and ignored, as the entry above says, and now documented so (ORML-425). See [Converting a key's
  delete action](docs/migrations.md#converting-a-keys-delete-action).
  On SQLite a key that a column declares inline with a name is no longer skipped silently (the unit used to be recorded as applied
  over nothing): it is refused by name unless its delete action is already the target. A referenced column that SQLite lets a name be,
  such as `match`, is no longer read as a `MATCH` clause.
- The derived `Down` of a `CreateSequence` that skips a sequence it did not create no longer drops it (ORML-388, ORML-509). A
  `CreateSequence` with `ifNotExists` (the default) is decided in the migration's own transaction against the catalogue and
  marks the sequence it creates with the comment `ormlite:created:<migration version>`; its derived inverse is a `DropSequence`
  with the new `init` property `OnlyIfCreated` (the one public addition, false for every drop you write), which drops the
  sequence only when it carries its own migration's marker and otherwise leaves it. A guarded create over a table, an index or a
  view of that name is now refused by name and kind and the unit rolls back, where it used to skip. A strict create
  (`ifNotExists: false`) and a `DropSequence` you write keep the plain statements. **Behaviour change:** a sequence made by an
  earlier version of the library has no marker, so reverting its migration now leaves the sequence; write `DropSequence` to drop
  it. The version of the migration reaches the PostgreSQL unit through an internal interface; `IMigrationPlanner` is unchanged.
- A conditional create keeps its derived inverse (ORML-509, decision only): `CreateTable`, `CreateIndex` and `AddColumn` stay
  `Reversible` with the plain `DropTable`, `DropIndex` and `DropColumn` as their derived `Down`, and the build-time scan counts
  them reversible, as before. Their `Up` is a no-op when the object already exists and a revert then drops that object, a
  table with its rows or a column with its values; [What a derived Down removes](docs/migrations.md#what-a-derived-down-removes)
  states the hazard and the way out (a `Down` of your own, or `Irreversible`), and unit tests pin the classification.
- `INodeVisitor` gains seven members: `Visit(CheckDef)` (ORML-281), `Visit(UniqueDef)` and `Visit(AddConstraint)` (ORML-286),
  `Visit(UpdateData)` and `Visit(DeleteDataWhere)` (ORML-284), `Visit(InsertSelect)` and `Visit(NewUuid)` (ORML-285). Each has a
  default body that refuses by name, so it is neither a source nor a binary break for a type that implements the interface
  directly; `StandardSerializer` writes them, and its `Visit(NewUuid)` throws `NotSupportedException` unless a provider
  overrides it, so a serializer built on `StandardSerializer` needs nothing.
- `ColumnDef` gains the `Check` init property, which both serializers write after the column's other clauses, and a column
  that carries one is never added with the native `ADD COLUMN` on SQLite (it goes through the rebuild); `DdlKw` gains `Check` (ORML-281).
- Two constraints of one `CreateTable` that carry the same name are now refused by
  name, compared without regard to ASCII case, on the builder and for a hand-built `CreateTable` too (SQLite used to accept the
  same name twice without a word). Two columns declared `primaryKey: true` in one `CreateTable` are refused by name when
  `MigrationBuilder.CreateTable` returns; the database refused them when the migration ran before (ORML-286).
- A maintenance statement's diagnostic event now covers the provider's read of the answer and the reader's disposal, not
  only the execution (ORML-295, ORML-299). Two behaviour changes follow. The `Elapsed` of a maintenance event now includes
  the provider's read of the answer and what the driver does when the reader is disposed, so it is longer than before (the
  statement's OpenTelemetry activity spans the same interval). A failing read is now the event's `Error`: an exception the
  provider's read throws, such as `MaintenanceUnexpectedResponseException`, used to leave `Error` null on the one event, and
  is now that event's `Error` at `Error` level, even when `StatementLevel` is `None` (while diagnostics report anything at
  all: a slow threshold with a `SlowLevel` or a `TransactionLevel` is set; with every level `None` nothing is reported). What
  the caller receives is unchanged: the exception is never wrapped, and it is still the same instance. One thing is new
  there: when the read throws and the reader then also fails to dispose, the caller now gets the read's exception (the
  disposal's used to replace it); when the read succeeds and the disposal throws, that exception surfaces as before.
  The count of events is unchanged, one per command (two
  for the VACUUM pair). Ordinary reader statements still end when their reader opens. A provider's `ReadCheckpointAsync`
  and `ReadIntegrityCheckAsync` read only the reader they are given and run no statement of their own on the connection.
- **Binary compatibility.** The two long members, `AddForeignKeyWithActions` and `AddCompositeForeignKey` (ORML-278 added them
  under the name `AddForeignKey`; ORML-379 gave them their own names) gain a trailing optional `bool ifNotExists` parameter (ORML-277), so an assembly compiled against the earlier
  build must be recompiled; the appended parameter changes no call (the rename of the members is the ORML-379 entry under
  Changed), and the five-string member keeps its exact signature. The library is
  pre-release and the parameter is appended last on purpose, as ORML-278 decided.
- `DropForeignKey` and `DropForeignKeyGuarded` now drop foreign keys only on PostgreSQL as well (ORML-277): a constraint of another kind that carries
  the name was dropped there before, because `DROP CONSTRAINT` is kind-blind, and is now refused by name after one
  catalogue read (a NOT NULL row of PostgreSQL 18 points at `AlterColumn`); SQLite already refused it. The two-argument form
  also refuses a name over 63 bytes on PostgreSQL, where it used to reach the server, which cut the name. Use `DropConstraint` to drop a constraint of any kind.
- The three foreign key members (`AddForeignKey`, `AddForeignKeyWithActions`, `AddCompositeForeignKey`) now ask the provider for `AlterConstraint`, as `DropForeignKey` always did, so a provider
  that states it `None` refuses the operation by name before any statement of the run (ORML-277). Both shipped providers
  hold it, so nothing changes for them.
- `ISchemaCatalog` gains a default member, `ConstraintAsync(table, name, ct)` (ORML-277). A catalogue written before it
  keeps compiling, and a guarded constraint operation against it fails with `NotSupportedException` naming its type rather
  than answering "absent". A catalogue that wraps another one must forward the member, in the words used for
  `ISqlProvider.BeginMigrationUnitAsync`: a wrapper that does not forward it refuses the first guarded add.
- `CatalogConstraintKind` has seven members, `Exclusion`, `ConstraintTrigger` and `NotNull` appended after the four
  (ORML-277); only PostgreSQL reports them.
- A SQLite drop by a name that two constraints carry is refused by name, and a plain foreign key add over a name an inline
  `CONSTRAINT <name>` clause carries is refused as a duplicate (ORML-277).
- A call `DeleteData("t", null)` with a bare `null` literal throws `ArgumentException` at run time (no values) as it did in 0.1.0:
  `DeleteData` is the one member of that name, so the call binds to it (on `main` between 0.1.0 and ORML-379 it did not
  compile: it was ambiguous with the predicate member, which was also called `DeleteData`).
- `Capability` gains `GeneratedUuid` as its last member and both capability manifests state it (ORML-285).
- Review follow-ups of the typed migration and table-read items (ORML-162, section 803), all before a first release of those members: a
  `ColumnValue.NewUuid()` term is refused in a CHECK by name, at the call and for a hand-built node, as the clock is (ORML-281, ORML-285); an
  `AddColumn` whose column carries a check is refused for a table the library keeps for itself (ORML-281); `TableConstraints.ForeignKey` refuses a
  null, blank or untypable name at the call by parameter name (ORML-286); the SQLite planner refuses a `UNIQUE` or table-level `PRIMARY KEY` that
  names `a` and `A` as one column named twice (ORML-286); the SQLite catalogue compares the names of tables and views as SQLite does, ASCII case
  only, so a view whose name differs from a table by a non-ASCII letter is not that table (ORML-291); `StreamTableAsync` copies its options, the
  order list included, when it is called (ORML-291); a name the serializer writes without quotes (a bare column, an alias) in a hand-built
  node is refused by name on the migration path when it is not a plain name, a hand-built `SET` slot that is not an `Assignment` is refused, and the typed
  statement executor applies the identifier limit and SQLite's `a`/`A` refusal to `UpdateData`, `DeleteDataWhere` and `InsertSelect` as a migration does
  (ORML-284, ORML-285). The limits that stay are written in
  [migrations](docs/migrations.md) (hand-built nodes, the executor path, constraint names across providers) and
  [queries](docs/queries.md#read-a-table-by-name) (SQLite table reads).
- `INodeVisitor` gains `Visit(DropConstraint)` (ORML-277), with a default body that refuses by name, so a type
  that implements the interface directly needs no change; `StandardSerializer` writes it, and a visitor that derives from it
  needs nothing.
- A partial index's filter is held to the provider's identifier limit (ORML-280): a column that the filter of a `CreateIndex`
  names (written with `IndexCondition` or with a `ColumnPredicate`) with more UTF-8 bytes than the provider keeps of a name
  is refused by name with `IdentifierTooLongException` when the migration is validated. PostgreSQL keeps 63 bytes and would
  have addressed another column that starts with the same bytes; SQLite states no limit, so nothing changes there. A typed
  statement was not checked by this change; since ORML-376 it is (see below).
- **Not breaking for a type that implements `INodeVisitor` directly:** the interface gains `Visit(DecimalLit)` (ORML-280) with
  a default body that refuses by name, so such a class still compiles and loads; `StandardSerializer` and so the PostgreSQL
  and SQLite serializers already write it. A class that derives from `StandardSerializer` is not affected. `Fn` also gains `Length`, appended last,
  so no existing member changes its number; a serializer of your own that spells the members of `Fn` adds `length`.
- The assemblies of the library are public-signed with one key, and every `InternalsVisibleTo` grant between them names it
  (ORML-378): an assembly that is merely named like a friend (`Neemle.OrmLite.Tests`) sees no internal member. The key is
  public and is no secret, so this is no boundary against code that signs with it on purpose. **The identity of every
  assembly changes**: `PublicKeyToken` goes from `null` (the unsigned 0.1.0) to `0f85fe9110cb8a27`, so the `FullName` and
  the `AssemblyQualifiedName` of every type of the library change as well (a type name persisted with its assembly, a
  `Type.GetType` string or a configuration entry that names the old identity no longer resolves). Five assemblies are signed:
  `Neemle.OrmLite.Runtime`, `Neemle.OrmLite.Sql`, `Neemle.OrmLite.Sqlite`, `Neemle.OrmLite.Postgres` and the analyzer
  `Neemle.OrmLite.Generator` (`src/Directory.Build.props` signs every project under `src`). A `net10.0` consumer compiled
  against the unsigned assemblies binds to the signed ones unchanged, and its own `InternalsVisibleTo` is unaffected.
- Converting a foreign key's delete action (`ForeignKeyActionDdl.Up` and `Down`, the `ConvertForeignKeyAction` operation) keeps the
  update action the key has, on both providers. It used to write the update action the operation carried, `NO ACTION` unless the
  caller said otherwise, so a key written with `ON UPDATE CASCADE` lost it (ORML-278). The operation's own update action is now
  ignored when the key exists; the generated migrations are unchanged in effect, and the PostgreSQL text of a conversion is longer.
- `SchemaDiff.Compare` (and so `DevelopmentSchemaSync`) reports `ManualRequired` instead of `Changes` when the model adds a
  nullable column to a table that declares a foreign key, because the column may carry the key and the diff never creates a
  constraint; before, the key was dropped from the plan and the column was added without it (ORML-118). A new table that
  declares a foreign key was already `ManualRequired` and is unchanged. A model whose tables already match the database is
  still `NoOp`: unique constraints and other CHECK constraints are not compared with the database (the key, NOT NULL and the
  identity CHECK are). Foreign keys are compared since ORML-359, see below; this entry said they were not.
- Of several lock calls on one query the last one decides, strength and wait together: `ForNoKeyUpdate().ForUpdate()`
  is now `FOR UPDATE` (it was `FOR NO KEY UPDATE`, the key-preserving lock kept over a later plain one), and
  `ForNoKeyUpdate(LockWait.SkipLocked).ForUpdate(LockWait.NoWait)` is `FOR UPDATE NOWAIT` (ORML-233).
- An override now keeps the mapping attributes of the property it overrides, as C# attributes are inherited: `[Key]`
  (so an unannotated override no longer silently loses its key), `[Column]`, `[Index]`, `[ForeignKey]`, `[Reference]`,
  `[Numeric]`, `[JsonColumn]`, `[CalculatedLower]`, `[ManyToMany]`, the link and one-to-one attributes and
  `[RelationLoad]` take effect on it, also through generic, abstract and aliased bases. For each attribute the nearest
  declaration wins and replaces a farther one whole. Models that compiled before can now be refused: a get-only or
  set-only override of a `[Key]` property (`ORMLITE023`); a base `[Key]` overridden without an attribute beside the
  entity's own `[Key]` (`ORMLITE022`; mark the override `[NotAColumn]` to leave it out); a restated `[Key]` mixed with an
  unrestated numbered part (`ORMLITE040`); `[CalculatedLower]` on an override of an indexed property (`ORMLITE023`);
  an inherited `[RelationLoad]` on a class that does not carry `[RelationLoadLimits]` itself, since the limits
  attribute is not inherited (`ORMLITE037`; repeat the limits on the mapped class); a model mapped by
  `[ExternalMapping]` whose override of a base property inherits an ORM attribute such as `[NotAColumn]` (`ORMLITE053`,
  as when the attribute is written on the model's own property; the column used to be silently left out); and a leaf of
  an `[Embedded]` class that overrides a leaf carrying `[Index]` (`ORMLITE054`, as for a leaf that declares it).
  Also refused (ORML-345): a leaf of an `[Embedded]` class that overrides a base leaf carrying `[Key]`, or another ORM
  attribute a leaf does not take, without restating it (`ORMLITE050`, as when the attribute is written on the leaf; the
  message is unchanged; a leaf's inherited `[Column]`, `[Numeric]` and `[NotAColumn]` stay allowed).
  A link or navigation to an entity whose `[Key]` and `Id` are both left out with `[NotAColumn]` targets the default
  `id` column of type `Guid`, as for an entity without a key (ORML-262).
- Behaviour change (ORML-292): a write the library runs that breaks a unique, foreign key, check or not-null constraint
  now throws `ConstraintViolationException` instead of the driver's own exception. A handler that catches
  `PostgresException` or `SqliteException` around an ORM write, or filters on a driver type, stops matching for those
  four kinds; catch `ConstraintViolationException` (or `DbException`, which it derives from) and read the driver's
  exception from `InnerException`. Every other driver error is unchanged.
- Behaviour change (ORML-363): a delete or update of a PostgreSQL parent row that an `ON DELETE`/`ON UPDATE RESTRICT`
  foreign key blocks (SQLSTATE `23001`) now throws `ConstraintViolationException` of kind `ForeignKey` instead of the
  driver's `PostgresException`; code that catches `PostgresException` with `SqlState` `23001` must catch
  `ConstraintViolationException` (a `DbException`; `InnerException` is the `PostgresException`) instead.
  `PostgresProvider.ConstraintKindOf("23001")` returns `ForeignKey`. On SQLite a `RESTRICT`-blocked parent delete or update
  (extended code `1811`, shared with a trigger `RAISE`) stays the driver's `SqliteException`: a documented limit
  ([Constraint violations](docs/providers.md#constraint-violations)).
- `SchemaDiff.Compare` and `DevelopmentSchemaSync` compare the foreign keys of an existing table with the model's declarations
  (ORML-359): a declared key the table lacks, a key the table holds that the model does not declare, and a key held differently
  (another action, target or name, a deferrable, `MATCH FULL` or `NOT VALID` one) are `ManualRequired`; equal keys stay `NoOp`.
  Before, a removed or added key on an existing column was reported `NoOp`. The diff still never creates or drops a key. A
  database a model's own migrations created compares equal; a development database whose keys were changed by hand now needs
  a reviewed migration.
- A model that declares a one-to-one is `ManualRequired` in `SchemaDiff.Compare` and `DevelopmentSchemaSync`, whether its table is
  missing, extended with the relation's column or already matches, as a model with a declared index already was: the unique index
  of the relation cannot be observed (ORML-357). An unchanged one-to-one model reported `NoOp` before and is `ManualRequired`
  now; create or change a one-to-one by a reviewed migration.
- The development sync's baseline route (a model whose baseline is not in the history yet) runs the migrations of the model's
  managed tables only and creates them strictly (ORML-358, ORML-354): a table the model only maps gets no table from it,
  and a table created between the observation and the apply is refused by the database, which rolls
  the unit back with no receipt, instead of being adopted. A retry after an interrupted baseline records the index and
  reconciliation receipts that were missing and returns `NoOp` (ORML-355).
- Reading a named read (`db.Query(cte)`) as entities with a relation-loading policy, or in a relation scope, stays refused
  as a permanent limitation, and the `GraphRequestException` message now says why and what to do instead. `Error` is
  still `UnsupportedShape` (ORML-180).

### Entity mapping

- `[Embedded(prefix)]` flattens a plain class into its entity's table as `prefix_leaf` columns. On a nullable property
  (`Address?`) a row whose leaves are all NULL reads back as a null object; a non-nullable property is always present,
  and writing it while it holds null throws an `ArgumentException`. An `[Index("Container.Leaf")]` on the entity
  indexes a leaf; an `[Index]` on the embedded property or on a leaf of its class is refused (`ORMLITE054`). A leaf
  takes `[Column]` and `[Numeric]`, and `[NotAColumn]` leaves a property of the class out.
- `[SingleTable(table, column)]` on an abstract root with sealed `[Variant(value)]` subclasses, classes or record
  classes, stores a family in one table with a discriminator; the root's repository reads the concrete variant and a
  variant's repository only sees its own rows. References, collections and many-to-many work on a family. A variant only
  adds members: any property or field it declares with a name the root (or a base of the root) already has, by `new` or
  as a field, is refused (`ORMLITE055`); a root member the variant cannot see (private, or internal to another assembly)
  is not hidden. A plain override of a root virtual or abstract column property takes the root member's whole mapping; a
  plain override of a root `[NotAColumn]` or calculated property keeps that mapping too (no column, or the root's
  calculated field). Soft delete, `[ForeignKey]`,
  one-to-one, a variant's own many-to-many, index, key (a generated key included) or calculated field, a variant's own
  `[Version]`, and an override whose own attributes map a
  root column differently from the root (an override that repeats the root's mapping exactly is accepted) are refused
  too (`ORMLITE055`); a variant's own key, generated key, composite key part or `[Version]` is that one error and
  nothing after it (no `ORMLITE022`, `ORMLITE040` or `ORMLITE041` on the key it refuses). A variant the generated code cannot
  name (generic, nested in a generic type, file-local, private) is refused as any entity is (`ORMLITE025`) and left out of
  its family (columns of it that collide with the family's, such as one named like the discriminator, still add
  `ORMLITE052`). The family's columns, the read aliases of the root's calculated fields and the discriminator share
  one name space; a name used twice is refused (`ORMLITE052`), once: a calculated alias of a family member is not also
  reported as `ORMLITE023`, nor an embedded leaf column as `ORMLITE051`. A family gets no typed join registrations.
- `[ExternalMapping(typeof(Model), table)]` with `[ExternalColumn]` on a static partial class maps a model that carries
  no ORM attribute; the generator fills that class with the model's repository. An ORM attribute on the model, on a
  property or on the class (`[Index]`, `[SoftDelete]` and the like), is refused (`ORMLITE053`), and so are two
  `[ExternalColumn]`s on one column (compared ignoring case), a marker named like a member it receives (`Map`,
  `Query`, `Table` and the others) and a file-local marker, which the generated file cannot extend.
- The generated `new T()` of an entity, an embedded class or an externally mapped model calls the parameterless
  constructor, otherwise the only constructor callable without arguments. Two or more of those with no parameterless
  one are refused (`ORMLITE024`, `ORMLITE050`, `ORMLITE053`) instead of generating code that does not compile.
- A variant's upsert and bulk insert write its discriminator and never update a sibling's row, and a bulk insert counts
  the discriminator among the parameters that size each statement; `WhereExists` and graph references to a variant
  read only its rows. A family is not a typed join source.
- Generator errors `ORMLITE050` to `ORMLITE055` name what a mapping cannot do.
- With typed JSON columns: a variant's own `[JsonColumn]` member works as on any entity, through the built-in codec from the
  variant's and the root's repositories; a property marked both
  `[Embedded]` and `[JsonColumn]` is refused (`ORMLITE050`).

### Typed joins

- A join predicate (an ON, a result WHERE or a captured source filter) nests at most 128 levels deep, whatever
  `JoinLimits.MaxPredicateNodes` allows, and an ON counts one more level for each captured filter of its right source;
  a deeper one is refused with `JoinError.LimitExceeded` before any SQL is built.
- A joined read validates its plan when it is compiled, before its command and before it publishes the rows, no longer
  once more for every row it reads.

### Added

- Typed JSON columns: `[JsonColumn]` on a property of a record, class, struct, list, dictionary, enum or `JsonLiteValue`
  (each also nullable) stores it as a JSON column (`jsonb` on PostgreSQL, JSON text on SQLite), read and written through
  Neemle.JsonLite, the built-in codec, with no reflection and no serializer of the library's own. The `Neemle.OrmLite`
  package depends on Neemle.JsonLite (0.1.1 or later) and registers `Neemle.OrmLite.JsonColumnAttribute` as a JsonLite
  root itself, keeping any `JsonLiteRootAttributes` the project lists (the list is read with any separator, `;`, `,`, spaces, tabs
  and line breaks, repeats are dropped, and it is written with `,`, because a `;` list is cut at its first entry when the
  compiler reads it), so nothing is configured: the generated row mapper,
  insert and update call `Neemle.JsonLite.JsonCodec`; a typed value in a `Row<T>` (InsertManyAsync, UpsertAsync) or a
  `Query().Set`/`SetCoalesce` is written through it too, a null is SQL NULL, and `Db.JsonKeyEquals`, `Db.JsonHasKey`,
  `Db.JsonArrayContainsString` and `Db.JsonArrayContainsAny` take such a property (a column that is not JSON is
  refused). A type JsonLite cannot write (a tuple, `object`, a set, a multi-dimensional array, `byte[]`, an interface,
  a framework type outside its list) is JsonLite's `JSONLITE001` build error naming the type; stored text the type
  cannot read is JsonLite's `JsonException`. A `[JsonColumn]` on a scalar (a number, `bool`, `char`, `string`, date, time or `Guid`, nullable or not) is the build error
  `ORMLITE056`; an enum is accepted with the other document shapes. `Jsonb` is unchanged.
- Composite keys: two to four `[Key(Order = n)]` properties form one key; the generated `GetAsync`, `UpdateAsync`
  and `DeleteAsync` take every part (update and delete return the affected row count) and the baseline creates one
  ordered `PRIMARY KEY`. `EntityDescriptor.CompositeKey(...)` must name every key property exactly once: any other
  list (an unknown, missing or repeated name, or no name at all) throws `InvalidOperationException` before a keyed
  statement is built, and every keyed path reads the key from that one check (the single-key get, delete and
  generated insert included). A composite key in a relation, foreign key or graph is refused (`ORMLITE026`, `UnsupportedKey`);
  an invalid declaration is `ORMLITE040`, and such an entity (a single key numbered above 1 included) gets no keyed
  get, update or delete.
- Database-generated keys: `[Key, DatabaseGenerated]` on an int or long key; the insert uses `RETURNING` and sets the
  key on the entity (PostgreSQL identity, SQLite `INTEGER PRIMARY KEY AUTOINCREMENT`, an int key held to the int
  range); an insert that returns no row throws; otherwise `ORMLITE041` (a mark on an indexer included). For such an
  entity, a `Query().InsertManyAsync` or `Query().UpsertAsync` row that names the key (a value or `WithNow`), and a `Query().Set` (or
  `UpsertSet`) assignment to it, throw `ArgumentException` before any SQL on both providers; a row that leaves the key
  out is numbered by the database. Schema diff reports a PostgreSQL identity whose generation mode or sequence options
  are not the baseline's (`GENERATED ALWAYS`, `CYCLE`, another bound, start, increment or cache) as `identity-policy`,
  which needs a manual review. An override of a `[DatabaseGenerated]` or `[Version]` property keeps the mark.
- Row versions: `[Version]` on a long; the generated update and delete match it and throw
  `OptimisticConcurrencyException` when no row matched, and so does the row-form `OrmExec.UpdateAsync`, while
  `OrmExec.DeleteAsync` by a key alone refuses a versioned descriptor; a version at `long.MaxValue` is refused before
  any SQL; otherwise `ORMLITE042` (a mark on an indexer included).
- A graph save of an entity with a database-generated key or a row version is refused: `ORMLITE043` at the
  `GraphSave.SaveAsync` call, `GraphSaveError.UnsupportedMapping` at run time; so is an orphan-collection replacement
  with such a parent or child: `ORMLITE043` at the `OrphanCollections.BeginAsync` call, `OrphanError.UnsupportedMapping`
  at run time.
- Lifecycle hooks: `db.Subscribe(IEntitySubscriber<T>)` runs Before/After hooks around the generated insert, update
  and delete. The generated insert and update call the entity forms of `OrmExec` (`InsertEntityAsync`,
  `UpdateEntityAsync`); the generated delete runs `OrmSubscribers.BeforeDeleteAsync`/`AfterDeleteAsync` around
  `OrmExec.DeleteAsync` (single key) or `OrmExec.DeleteEntityAsync` (composite or versioned key), each hook with a
  read-only copy of the key; a composite get calls `GetByKeyAsync`. The signatures of the generated members are
  unchanged for single-key entities.

### Fixed

- The generator no longer ends in `ORMLITE031` `InsufficientExecutionStackException` when it runs short of stack while
  laying out a member it adds (a one-to-one loader, a graph-save, relation-loading, orphan or join registration): the
  member stays as written and compiles the same (ORML-393).
- `AlterColumn` on SQLite no longer repeats stored column text (ORML-392): the refusal of a stored column the library cannot split names the column,
  the table and the reason only (a stored default such as a token no longer reaches the exception message or a log), and the stale-type
  refusal names the stated type only. The stale-type guard compares the decimal `COLLATE` and `CHECK` by kind and detail, so a quoted
  collation name, a `CONSTRAINT` prefix, other spacing or letter case is no longer refused as a stale type; a different precision or
  scale, a missing clause or an extra word in the `CHECK` still is.
- A refusal of a string literal on PostgreSQL reports the index in the caller's text (ORML-375): a text with a backslash
  before a NUL or a lone surrogate was reported one place late per backslash, because the backslash was doubled before
  the check. The refusal of a NUL or an unpaired surrogate in a name, a string literal and a `Like` / `ILike` escape
  character (ORML-367) is now pinned by `InvalidSqlTextCharacterTests` (144 cases, no longer held) and by a hand-written
  matrix of routes and places (`SqlTextRefusalMatrixTests`); a `Like` / `ILike` with a backslash, quote or other escape
  character is proved on a real PostgreSQL, with `standard_conforming_strings` on and, on PostgreSQL 18, off
  (`PostgresLikeEscapeBackslashTests`).
- A typed statement with a null `NodeList` or a null required `Node` slot of a library node (`Select.Columns`, `Where.Terms`, `InList.Items`, `Insert.Rows`, `CaseWhen.Condition` and the rest) is refused before any command with an `ArgumentException` whose `ParamName` is `statement` and whose message names the owner and the member, in the Node form on a context and in a unit; `StatementCompiler.Compile` refuses it with `ParamName` `tree`. It was an unnamed `ArgumentNullException` or `NullReferenceException` from `Children()`, or from the serializer for `CaseWhen`. A null `Node` given to a run member reports `ParamName` `statement` (it was `tree`), and `ExecuteAsync` of a read root that holds a refusal reports the refusal, not that the statement does not write (ORML-382). See [Queries](docs/queries.md).
- A typed statement refuses a `ColumnRef` whose owner is not an `AliasRef` or a `TableRef` (`ColumnRef.Owner is not a name node`: `ColumnRef("e2", IntLit(1), Bare)` was the number `1.e2`) and a `Star` qualifier written bare that is a reserved word (`Star.Qualifier is a reserved word`: `distinct.*`), before any command, in the Node and the Statement forms (ORML-383). The serializer text is unchanged. See [Queries](docs/queries.md).
- Diagnostics redact a parameter value by the parameter's name as well as by the value (ORML-385): with `LogParameters` on, a
  parameter named as a secret label (`Param.Alias` `password`, `@api_key`, `:token`, `pin`) has its value replaced by
  `[redacted]` in `StatementEvent.Parameters` whatever the value looks like, for every statement of the library. See
  [Parameter values and redaction](docs/diagnostics.md#parameter-values-and-redaction).
- `DropView` and `DropViews` are no longer a build error for a project that lists a provider without `ObjectMarker` (ORML-403): their node asks
  for no capability unless a definition is materialized, so ORMLITE016 listed a need the runner does not have.
- The migration runner refuses an operation whose capability the provider it was given states as `None` even when that provider
  forwards the `Planner` of another provider (ORML-381): `MigrationRunner.ApplyAsync`, `RunAsync` and `RevertAsync` check the
  capabilities of every operation (nested ones included) against the given provider right after the planner has validated them (an argument error of a hand-built node still comes first), so a wrapper that
  states `AlterConstraint` as `None` and forwards its `Planner` is refused with `CapabilityNotSupportedException` for
  `AddForeignKey`, `DropForeignKey` and `ConvertForeignKeyAction`, where the forwarded planner validated against the wrapped provider
  and the key was installed. A provider written elsewhere whose planner relied on that bypass is now refused. `ApplyAsync` and
  `RevertAsync` refuse before a connection opens; `RunAsync` refuses at the validation of the pending migrations, before the first
  statement of any of them and before any is recorded (it has read the history by then), and it does
  not check a migration that is already applied. Only the capability rule is added: identifier and raw-SQL scope rules stay
  with the provider's planner, and the owned-object rule is held by the runner itself before that planner for a provider that
  hands out one (ORML-434), so the shipped providers and a wrapper that runs `Raw` for the provider it forwards to are
  unchanged. See [migrations](docs/migrations.md#what-the-runner-refuses-by-capability).
- `ORMLITE016` now sees a capability member that is reached as a method group, a delegate conversion (ORML-361): a build that converts
  a `MigrationBuilder`, `IndexTerm`, `IndexMethod` or `ColumnValue` member that needs a capability, or a member marked
  `[RequiresCapability]`, for a provider that does not support the capability, as in `Func<string, bool, MigrationBuilder> f =
  b.DropFunction;` or `var f = b.AddForeignKey;`, now fails with `ORMLITE016`; it did not before, so the build of a project that
  names such a provider in `OrmLiteProviders` and converts such a member can now fail where it passed. The diagnostic is reported
  once, at the conversion; invoking the delegate reports nothing more, and a call is still reported once. A method group cannot
  show the arguments of the call, so it reports only the member's argument-independent needs (`AddForeignKey` reports
  `AlterConstraint`; the capability that depends on a `ColumnType`, a constant `ifNotExists` or a `JsonKeyOf` order is read from
  a call). Reflection, `Delegate.CreateDelegate` and `nameof` are not analyzed. A member of a type of yours that reuses a library
  type's full name is no longer reported (the listed members were matched by name only, a call included). The run-time refusal is unchanged. A list of providers written with ';'
  (the example of the build-properties page, and the list the package makes from the provider packages) was checked for its first
  provider only, because the compiler cuts the editorconfig line the build wrote at ';': the build now writes ',' (values with
  `%`, `@` or `$` are left as written), so every provider of the list is checked. The build does not report
  `MaterializedView` for a materialized view (`CreateViews` with `Materialized = true` on SQLite, for one) and lists `DropView` under
  `ObjectMarker`; both are documented limits of the member table, and the run-time refusal covers them. See
  [generator diagnostics](docs/generator-diagnostics.md#provider-capabilities).
- `ORMLITE016` no longer advises "Use another member" for a member that has no other member to use (ORML-401): the message ends with a
  remedy chosen by capability. For `ObjectComment` (`SetTableComment`, `SetColumnComment`), `StoredFunction` (`DropFunction`), `ObjectMarker`
  (the view members and the soft-delete and live-only DDL helpers), `Sequence`, `AlterColumn` and `AlterConstraint` it now says "Take 'provider' out
  of OrmLiteProviders, or guard the call for that provider and suppress ORMLITE016 around it."; every other capability keeps "Use another
  member or take 'provider' out of OrmLiteProviders." The id, the severity, the location and the first sentence of the message
  are unchanged; a project that suppresses or matches the diagnostic by id is not affected, one that matched the last sentence of the
  text sees the new one for those capabilities. See [generator diagnostics](docs/generator-diagnostics.md#provider-capabilities).
  `LiveOnlyConversionDdl.Up` and `Down` get that remedy for `PartialIndex` as well, because no other member converts an
  index to its live-only form.
- The PostgreSQL comment reads refuse a name over the identifier limit, and the default refusal names the right remedy (ORML-400):
  `PostgresCatalog.TableCommentAsync` and `ColumnCommentAsync` throw `IdentifierTooLongException` (kind `table` or `column`) for a
  table or column name over 63 bytes in UTF-8 (bytes, not characters; exactly 63 is read), before the query is sent. Before, the name
  went unchecked into `to_regclass`, which the server cuts at 63 bytes, so the read answered with the comment of the table the first
  63 bytes name; it now throws instead of answering. A NUL or lone-surrogate name is still an `ArgumentException` and is reported
  before the length. The default `ISchemaCatalog.TableCommentAsync` and `ColumnCommentAsync` (a catalog written before comments
  existed) still throw `NotSupportedException` naming the catalog, but now say to implement or forward both members instead of
  pointing at `Capabilities.Of(Capability.ObjectComment)`, which is no remedy. The other six catalog reads (`TableExistsAsync`,
  `ViewAsync`, `ColumnsAsync`, `IndexesAsync`, `ForeignKeysAsync` and `ConstraintAsync`, for the table, the view and the constraint
  name) refuse a name over 63 bytes the same way, before the query, where `to_regclass` or the name comparison cut it at 63 bytes
  and answered for another object (a guarded constraint operation was decided by that answer); a NUL or lone-surrogate name in
  them is an `ArgumentException`. See [Table and column comments](docs/migrations.md#table-and-column-comments).
- A hand-built string literal is held to what a SQL literal can carry, by `Validate` as by `Compile` (ORML-399): `DdlCompiler.Validate`,
  `Render` and `Compile` refuse a `StringLit` whose value holds a NUL or a lone surrogate, wherever the node stands (alone, in a `Script`,
  or as the text of a PostgreSQL `PgComment`), on both providers, with an `ArgumentException` named `StringLit.Value` (a null value is an
  `ArgumentNullException` of the same member). Before, `Validate` passed such a node and the refusal, if any, came from the SQL writer
  at `Compile` or never (a text cut at the NUL by the server). `MigrationBuilder.Add` still checks nothing; the refusal comes at
  validation, `Render` and `Compile`. The rule is the one detector of ORML-367 (`TextDefects`); a well-formed literal (quotes, a backslash,
  non-ASCII text, a whole surrogate pair) is unchanged, and the literals the typed members write (`DdlLiterals`) never held a defect.
  The same check holds every name a hand-built node holds, declared or only looked up (`DropTable`, `DropColumn`, `DropIndex`,
  `AlterColumn`, `CreateTable`, a `TableRef` of a `PgComment`, and so on): `Validate` refuses a NUL or lone surrogate in it by node and kind
  (`DropTable.table`), on SQLite too, where before it passed and only the SQL writer refused it at `Compile`, with the parameter name
  `identifier`. The name members of `AddForeignKey`, `ForeignKeyDef`, `ConvertForeignKeyAction`,
  `ConvertToLiveOnlyIndex`, `SoftDeleteColumn`, `SoftTrashBranch`, `NextValue` and the name members of the `Pg*` nodes
  are held the same way (ORML-407); the string members of the `Sqlite*` nodes are refused at `Compile`, by the writer,
  not by `Validate`. A node of the common set that a provider-realised node holds as a child (a `StringLit`, a
  `TableRef`, a `ColumnRef`, an `Aliased`, in a `PgComment`, a `PgRaise` or a `PgQuery`) is held by `Validate` as
  everywhere; the one exception is a `BareLit` as the default of a hand-built `AlterColumn` (ORML-399, below). See
  [A node built by hand](docs/migrations.md#change-or-remove-rows-by-condition).
- The default of a hand-built `AlterColumn` is held to what a default may be (ORML-399): a `BareLit` default is accepted
  by `DdlCompiler.Validate`, `Render` and `Compile` of both providers only as a plain finite number (an optional sign,
  ASCII digits with an optional point and digits or a point and digits, an optional exponent, no other character, and a
  finite `double`), and every other text (`NaN`, `Infinity`, `1e400`, `1` followed by a NUL, white space, a non-ASCII
  digit, `0x10`, `1;x`) is an `InvalidOperationException` that names the column and the table, says the default is not a
  plain finite number and repeats nothing of the text. Before, `double.TryParse` decided, so `NaN`, `Infinity`, `1e400`
  and a number with NULs after it passed `Validate` and were written as they stand. Accepted as before: a leading `+`,
  `1.`, `.5`, the exponent forms and `1e-400`; the builder is unchanged (`SetDefault(Node)` refuses every `BareLit`). A
  `StringLit` default with a NUL or a lone surrogate is refused as every `StringLit` is (above). The `BareLit` default
  of a hand-built `ColumnDef` (`CreateTable`, `AddColumn`) is still written as it stands. See [A default built by
  hand](docs/migrations.md#change-a-column).
- A migration unit validates what it is asked to plan (ORML-399): `IMigrationUnit.PlanAsync` of the SQLite and the PostgreSQL unit
  validates its operation with `DdlCompiler.Validate` before it reads the catalogue (the SQLite unit also runs the checks of its
  planner's `Validate`), for a caller that holds a unit and calls it without the runner. Before, the SQLite unit validated only a
  `Script`, and the PostgreSQL unit read the catalogue first. An operation that only the SQL writer refuses is refused as before,
  by the writer or by the name check of the catalogue read (a guarded `AddForeignKey` on a table with a NUL: an `ArgumentException`
  named `table`). Through the runner only a second validation of each operation is added.
- A comment text, and the table and column a comment op or a comment read addresses, are held to what a SQL literal can carry
  (ORML-398): `SetTableComment`, `SetColumnComment`, `PriorComment.Was` and a hand-built `SetComment` (by `DdlCompiler.Validate`
  and `Compile` alike) refuse a text, a table name or a column name that holds a lone surrogate, as well as a NUL, with an
  `ArgumentException` named by the parameter or field (`comment`, `previous`, `table`, `column`; `Text`, `Prior`, `Table`,
  `Column`), and `PostgresCatalog.TableCommentAsync` and `ColumnCommentAsync` refuse a NUL or lone-surrogate name before the
  query is sent. Before, such a text passed the call, `Validate` and `Compile` and failed late, at the driver and possibly after
  earlier migrations of the run had committed, and a NUL name reached `to_regclass` unchecked. The rule is the one detector of
  ORML-367 (`TextDefects`), so the private NUL rule of the comment text is gone; the message of the NUL refusal changed, its
  exception type and parameter name did not. A whole surrogate pair (an emoji) is still a text. See [Table and column
  comments](docs/migrations.md#table-and-column-comments).
- An identifier over the 63-byte limit of PostgreSQL is refused, not cut by the server (ORML-376). A typed data statement built
  from nodes that names a table, alias, column, common table, star qualifier, collation, the table or column of
  `InsertData` or `DeleteData`, or the target table of `UpdateData`, `DeleteDataWhere` or `InsertSelect` longer than 63 UTF-8 bytes (an é counts two) now throws `IdentifierTooLongException` before any
  command, in the Node form of `OrmContext` and `UnitOfWork` and in `StatementCompiler.Compile`; before, PostgreSQL cut the
  name and the statement acted on the table that has its 63-byte prefix (a `Delete` of `<63 bytes>_different` deleted the
  rows of `<63 bytes>`). The check rides the one walk that already decides what a tree may do and adds one byte count per
  name. Two migration operations that only reference an object are held to the limit too, by `DdlCompiler.Validate` and
  `Compile` alike: the source of a `RenameTable` (kind `table`) and the name of a `DropSequence` (kind `sequence`). Behaviour
  change: a `Down` that renames from, or drops, an over-long name now needs the 63-byte name. The PostgreSQL `ANALYZE` and `REINDEX` renderers and `RefreshMaterializedView` refuse a table, index or view name over
  63 bytes too (kind `view` for the refresh). The
  refusal message shows a control, format, line-separator or paragraph-separator character and a lone surrogate of
  the name as `<U+XXXX>`, never raw (`IdentifierTooLongException.Name` keeps the exact text). SQLite states no limit
  and is unchanged. Two existing tests of
  `RenameAndSequenceIdentifierTests` pinned the old behaviour and are inverted, with the owner's standing word, for the owner to
  confirm: `The_old_table_name_is_not_checked` is now `The_old_table_name_is_checked` and `A_long_drop_is_not_checked` is now
  `A_long_drop_is_checked`; each asserts the refusal and keeps a 63-byte control that renders. See [Run a typed
  statement](docs/queries.md#run-a-typed-statement), [Rename a table](docs/migrations.md#rename-a-table) and
  [Sequences](docs/migrations.md#sequences).
- A name or string literal with a NUL or half of a surrogate pair is refused (ORML-367): `SqlWriter.Ident` and `SqlWriter.Str`
  throw an `ArgumentException` (`ParamName` `identifier` or `value`) whose message shows the code point and its place; for a
  name it also shows up to 30 characters on each side, control, format, line-separator and
  paragraph-separator characters shown as `<U+XXXX>`; a
  refused string literal is not repeated. So a table, index, column or alias name, a
  string literal and a `Like` or `ILike` escape character holding either is refused before a command exists, on both
  providers and on every route that writes a name, the maintenance statements (`ANALYZE`, `REINDEX`) included. Before,
  the text was written as is and the driver turned a lone surrogate into U+FFFD, so `AnalyzeAsync` of
  `Sql.Table("victim" + (char)0xD800)` analyzed the table named `victim` and U+FFFD. Behaviour change: such a name or
  literal, written through the public `SqlWriter`, used to be accepted and is now refused; names with quotes, unicode,
  reserved words and whole surrogate pairs are written exactly as before, and the messages of the typed DDL literal
  refusals do not change. The one definition of the defect, `TextDefects` (internal, formerly `DdlLiterals.TextDefect`),
  is shared with the writer through a keyed `InternalsVisibleTo` grant from the runtime assembly to the SQL assembly.
  Two existing tests that list the runtime's grants as a closed set (`InternalsGrantTests`,
  `OrmLiteRuntimeVisibilityRosterTests`) name the new grantee; both still refuse any other grant (an edit of existing
  tests, with the owner's standing word, for the owner to confirm). A hand-built PostgreSQL `PgComment` whose `ObjectKind` is
  not one of TABLE, COLUMN, VIEW, MATERIALIZED VIEW, INDEX, TRIGGER or SEQUENCE (the kinds the library writes) is refused with
  an `ArgumentException` named `node`: the kind was written as a bare word, so a hand-built node could append a second
  statement (a member of the provider-realised nodes, `Pg*` and `Sqlite*`, that is written bare is otherwise not
  refused).
  A hand-built `PgComment` with no kind is an `ArgumentNullException` named `node`, not a `NullReferenceException`, and the
  window of a refused name never shows half of a whole surrogate pair at its edge. See [Maintenance](docs/maintenance.md#analyze) and
  [Run a typed statement](docs/queries.md#run-a-typed-statement).
- PostgreSQL index reconcile (ORML-409 C2): the reconcile compared the definition of the stored index with the one of its probe
  after removing the table part from each side by different means (`replace` over every occurrence on the stored side,
  `regexp_replace` over the first match on the probe side), so an unchanged index whose key or filter literal held the text
  ` ON <table> USING `, or whose index name held ` ON x USING `, never compared equal and was dropped and created again on every
  reconcile, under an `ACCESS EXCLUSIVE` lock. The reconcile now builds the exact prefix `CREATE [UNIQUE ]INDEX <name> ON
  <schema>.<table> USING ` from the catalog, removes it by its length, once, from each definition and compares the rest; a
  definition that does not start with it is compared whole and so rebuilds the index. An unchanged index is kept (the same
  `oid`); a changed key, filter or uniqueness still replaces it. An index on a table whose quoted name holds a space was not
  affected (the probe table is named by the library) and is pinned by a test. The prefix quotes every identifier as the
  session does (`quote_all_identifiers` on made it miss the probe and rebuild every index on every run) and writes `ON ONLY`
  for the index of a partitioned table (it was rebuilt on every run too). The SQLite half of the same defect (ORML-409 C1)
  is the token compare of the entry below. See [What the PostgreSQL reconciliation
  compares](docs/migrations.md#partial-indexes).
- Index filters and the index reconcile (ORML-353; the SQLite compare is also ORML-409 C1, the outer identity also ORML-435 F1):
  three defects found by the ORML-279 review. (1) The SQLite index reconcile compared the stored and the rendered text after
  collapsing every white space run and removing the words `IF NOT EXISTS` everywhere, quoted literals included, so a filter
  literal that changed by a space, a newline or those words kept the old index; it now compares the two texts as SQLite tokens
  (white space and comments between tokens ignored, `IF NOT EXISTS` ignored only directly after `INDEX`, a quoted literal or
  name compared by its exact contents) and replaces the index. (2) The SQLite serializer wrote a flag as the bare word `true` or
  `false`, which SQLite reads as a column of that name when the table has one, so a unique partial index on `active = true`
  could accept duplicates; it now writes `1` or `0` in every expression (index filter, `WHERE`, `CHECK`, `ON`, projection,
  `SET`, data literal) and keeps `true` and `false` only inside a column `DEFAULT`, which cannot see columns; PostgreSQL is
  unchanged, and the text of every SQLite statement that carries a flag literal changes. (3) The identity text of an index
  filter was ambiguous (a text holding `and status Equal b` and two conditions, the flag `true` and the text `True`, the number
  `1` and the text `1` shared a text), and the table, index name and column names of the outer identity were joined unescaped;
  an index condition now writes `column:operator` and a typed value (`:s:<length>:<escaped text>`, `:i:<number>`,
  `:b:true`), and one internal helper escapes the structural characters of terms, conditions and, with a narrower set, of the
  outer names. **Behaviour change, one time:** the hash of a set that holds an index with a filter, or a name with a backslash,
  comma or bar, changes, so the reconcile version `9900_orm_index_reconcile_<token>_<hash>` is renamed once for such a
  database; `MigrateAsync` runs the renamed reconcile once, which is idempotent (an index that stands as declared is not
  rebuilt, a drifted one, such as a SQLite filter written with the bare `true`, is replaced once) and records it beside the old
  version. A set with no filter keeps its hash. Until the reconciliation has replaced such an index, the orphan check of a
  replacement accepts both spellings of a flag in the stored index text. No public signature changes. See [Partial
  indexes](docs/migrations.md#partial-indexes) and [How reconciliation versions are
  assigned](docs/migrations.md#how-reconciliation-versions-are-assigned).
- Index identity and one documentation sentence (ORML-435; the outer identity is F1 and is the end of the entry above): (F3)
  `IndexTerm.Collate("")` (and the generator's `IndexTerm.Of(..., "", ...)`) is a different term from a term without a
  collation but had the same identity text, hence the same hash; the empty collation is now written as a backslash and a zero,
  which no escaped text contains, so no two different terms share an identity, the empty collation included, and no other
  term, a missing collation included, changes its identity or its hash. No engine accepts an empty collation, so no valid
  index is affected. (F2) The SQLite paragraph of [Migrations](docs/migrations.md#index-a-json-key-or-search-inside-a-document) said an insert, an update or
  any delete fails with `unknown function` when another tool writes a table that has an index over the library's functions; an
  unfiltered `DELETE FROM` may succeed (SQLite can empty a table without reading its indexes, which depends on the SQLite
  version). It now lists the insert, the update, the delete with a `WHERE` clause, `REINDEX` and `PRAGMA integrity_check` and
  says so. Documentation only; no behaviour changes.
- PostgreSQL (ORML-441): a custom-field name, the `ESCAPE` character of a hand-built `Like` or `ILike`, the entity and
  table text of a trash branch, or a nested statement that holds a backslash is now written as an escape string, so it
  means the same whatever `standard_conforming_strings` is (PostgreSQL 16 to 18 still allow it off; 19 refuses it). The
  real on/off case now runs in CI on PostgreSQL 18 (the new class `PostgresStandardConformingStringsTests`, see Added):
  the JSON-key index of every attack key is the same under `standard_conforming_strings` on and off. A `Number` or
  `Boolean` `JsonKeyOf` index stays refused by name on PostgreSQL; the documentation now says why and which indexes to
  use instead ([Migrations](docs/migrations.md#index-a-json-key-or-search-inside-a-document)).
- A single-table family or an entity of several hundred columns no longer ends in `ORMLITE031`
  (`InsufficientExecutionStackException`, ORML-517), and a generic or nested-in-generic `[Variant]` no longer ends in it
  with `GEN003` (ORML-516): the generator wrote the descriptor of an entity as one call chain with a link per column (a
  family's root carries the union of its variants' columns) and rewrote it with Roslyn's rewriter, one stack frame per link,
  so the number of columns decided the crash, not the number of variants; and it named a variant that no generated class
  stands for. A family has no limit on its variants; the generated code of the sizes that already worked is unchanged.
- Two properties of a `[Table]` or `[View]` entity that map to the same column (compared ignoring case) are refused at
  build time as `ORMLITE023`, one error at each of the properties, naming the column and the others. The generator used
  to accept them silently, and the generated module initializer of a table then threw `TypeInitializationException`
  when the assembly loaded, which broke every entity of the assembly, not only that one. Give one of the properties its
  own column with `[Column]`, or mark it `[NotAColumn]`. This also refuses a pair that differs only in case (for
  example `Name` and `NAME`) and any clash on a `[View]`, which loaded before; renaming one with `[Column]` or marking it
  `[NotAColumn]` fixes it (ORML-263).
- A `Query().InsertManyAsync` of one row that names no column inserts every column's default with
  `DEFAULT VALUES` on both providers (it rendered `() VALUES ()`, a syntax error). `DEFAULT VALUES` is exactly one
  row, so several such rows in one call, and an upsert of one, throw `InvalidOperationException` before any SQL.
- A hand-built mixed-case bare alias used as a `Star` qualifier (`TableRef("t", "Mixed")` with `Star("Mixed")`) now
  fails on PostgreSQL with 42P01 where it previously worked, because the qualifier is quoted from now on (write such an
  alias in lowercase), and a reserved-word qualifier (a table named `order`) is still written bare; see the next entry
  (ORML-181).
- A `Star` qualifier is written as a quoted identifier when its bare spelling would not name the same table: a table or
  common table expression named in mixed case (`new Star("Mixed")` rendered `Mixed.*` and PostgreSQL read it as
  `mixed`), or a name with a quote, a space or a leading digit, whose embedded quote is now doubled. A plain lowercase
  qualifier such as the alias `o` keeps its bare spelling (ORML-181).
- `WhereIn` writes its column with its table when the query is a view definition (`MigrationBuilder.From<T>()`), as `Where`
  already did, so a stored view that joins a table with a column of the same name (`"branches"."id" IN (...)` beside
  `JOIN "leaves"`) is no longer refused as ambiguous: PostgreSQL 42702, SQLite "ambiguous column name". The subquery and
  the common table expression overloads are both covered; a query that is not a view definition renders as before
  (ORML-179).
- A query whose ordering was replaced no longer keeps the tables the replaced order terms read, so `AsCte(name)` and the
  other checks that refuse a name hiding a table the statement reads no longer refuse `OrderByPredicate(b =>
  Db.Exists<Leaf>(...)).OrderBy(...).AsCte("leaves")` (the rendered statement does not read `leaves`). A read is counted
  once per clause: a table another clause still reads, and the reads of terms added with `ThenBy`, stay refused
  (ORML-301).
- The package's build target `OrmLiteRegisterJsonLiteRoot` (it adds the library's root to `JsonLiteRootAttributes`) no longer decodes
  `%XX` escapes after it has normalised the list, and no longer hands the list to an item `Include` unchecked (ORML-429). A doubled
  escape (`%250A`) wrote a real line break into the generated editorconfig file, an entry with `*` or `?` was expanded as a file
  wildcard against the project directory, and `@(Compile)` as an item reference. The list is text until it is checked: roots are
  separated by any run of white space, `;` or `,`, and each must be a type name (identifiers joined by `.`, `+` for a nested type
  and the arity suffix of a generic attribute: the spellings JsonLite matches). Any other list fails the build with the new error
  `ORMLITE061`, before the list is written to the editorconfig file, and the message shows the first 64 characters of the list
  after its separators are collapsed to `,`, with every character that is not a letter, a digit, `_`, `.` or `,` replaced by `?`. **Behaviour change:** a list entry with other punctuation used to
  be passed on and now fails the build. See [Build properties](docs/build-properties.md#json-columns).
- A project that is given no Neemle.JsonLite analyzer (something in the project removed it from the compiler's analyzers) and maps a
  `[JsonColumn]` property now gets the build warning `ORMLITE062`, once per compilation at the first `[JsonColumn]` property, instead of
  a clean build and JsonLite's `InvalidOperationException` ("No json.lite codec is registered for T") at the first database call
  (ORML-395). The package's build assets set the compiler-visible property `OrmLiteJsonLiteGenerator` to `true` or `false` from the
  analyzers the compiler is given, and the generator warns for exactly `false`; a compilation the package's targets did not run for
  has no value and gets no warning; an analyzer given to the compiler by path (vendored, or a project reference) counts as loaded, and a
  project whose `[JsonColumn]` properties are all `Neemle.JsonLite.JsonLiteValue` is not warned (that codec is in JsonLite's runtime
  assembly). Excluding `analyzers` on a direct `Neemle.JsonLite` reference does not unload the generator (NuGet
  gives the analyzer through `Neemle.OrmLite`'s dependency), so it does not trigger the warning. Documented limits: a non-C# project
  gets no generated mapping at all, a null value of a `[JsonColumn]` property that is not declared nullable is refused only by the
  provider's `NOT NULL`, and a leftover `OrmLiteJsonCodec` property is still ignored without a message. See
  [Build properties](docs/build-properties.md#json-columns).
- A table that the `Join` of a view definition reads through a correlated `Db.Exists` belongs to the stored view, not to
  the query it was defined from: `query.AsView(...)` no longer makes `query.AsCte("loose")` refuse the name of that
  table. The definition still refuses, before `CREATE VIEW`, a common table expression that hides such a table, whether
  the name was attached before the `Join` or after it inside the column lambda (ORML-302).
- A `[Reference]` collection property that is not a `List<T>`, `IList<T>` or `IReadOnlyList<T>` of a `[Table]` entity,
  and a list of a `[View]` type (with or without `[Reference]`), now fails the build with `ORMLITE023`, naming the entity,
  the property and the way out, where the generator wrote a loader that called `ListOrm`, which does not exist (ORML-178).
  A `[View]` entity that holds a keyed `List` of a type that is not an entity compiled before and is now refused too.
  Ways out: put `[Table]` on the element type, store the list as a `[JsonColumn]`, or mark the property `[NotAColumn]`.
  A keyed `List<R>` or `List<A>` of a `[SingleTable]` root or `[Variant]` type never compiled and is refused the same way
  (no `[Table]` is possible on a family member; use `[JsonColumn]` or `[NotAColumn]`). A to-one `[Reference]` to a
  `[Table]` entity, family root or variant that implements `IEnumerable<T>` is not a collection and keeps its loader.
- A many-to-many link or a navigation targets the entity's scalar key, no longer a navigation (or collection) that carries
  `[Key]`, declared or inherited through an override: the link's key column was the navigation's column (such as
  `obsolete`) instead of the real key, and a `Guid` is assumed for it. A `[Key]` on a navigation is not a key here, nor is a
  navigation named `Id`; the target is the scalar `[Key]`, else a scalar `Id`, else the default `id` of type `Guid`. An
  entity with a `[Key]` on a navigation beside a scalar `[Key]` no longer counts as composite (ORML-344, ORML-262). No new
  diagnostic.
- The attributes in effect on an overriding property are resolved without a list or a set per level of the override chain
  (a deep chain allocates no more per lookup than a shallow one), and an attribute class declared `Inherited = false` is found
  only on the property that declares it, not on its overrides; no mapping attribute of the library is `Inherited = false`,
  so no mapping changes (ORML-346, ORML-347).
- The schema diff of a table with a composite primary key or a multi-column constraint index no longer fails on PostgreSQL
  with `SchemaDiffError.ProviderFailure` (the inspection found one role row per column of the constraint and expected
  one), and no longer reports the second part of a composite key as `ManualRequired` (`KeyOrConstraintChange`) on SQLite,
  where the key was compared as 0 or 1. The rows of one object are now read as one, and a key is compared by position
  and column set: identical composite keys are no difference, and a column more, a column fewer or another order in the
  model's key is a `KeyOrConstraintChange` on each column whose key position differs, the same on both providers. Only a
  table that exists is compared this way: a missing table with a composite key is still not created by schema diff
  (reported as `unsupported-declared-effects`), and so is a table whose entity declares an `[Index]`. A table made by
  `PrimaryKey(...)` and one made from an entity with a composite key both diff to `NoOp` against that entity. No public API
  changes (ORML-590).
- On the built-in SQLite provider, `VacuumAsync`, `AnalyzeAsync` and `ReindexAsync` no longer hold the calling thread for
  the driver's busy wait while another connection holds the database's write lock (ORML-305): the call takes the writer
  gate as before, then leaves the calling context before any connection opens or command runs, and returns its task
  at once. An exclusive scope's calls do the same. Awaiting the task still throws the driver's `SqliteException`
  unchanged after the same timeout, and the cancellation checks, the diagnostic events and the release order are
  unchanged; the token is checked again after the hop. Checkpoint, the integrity check, PostgreSQL and other providers
  are unchanged, and there is no public API, capability or dependency change. The demo gains `maintenance sqlite|postgres
  writes`, which runs all three operations through the public API
  ([demo guide](demo/README.md#run-all-three-writing-maintenance-operations)); see
  [Maintenance](docs/maintenance.md#how-every-call-runs) and [SQLite concurrency](docs/providers.md). Behavior to know:
  the writer gate stays held across the hop, so thread-pool starvation delays it; the checkpoint that VACUUM runs first
  is part of VACUUM and runs after the hop; and a scope call that is not awaited before the scope is disposed (outside the
  serial-await contract) now finds the scope disposed and faults its task with `ObjectDisposedException`, where it used
  to finish synchronously ([Inside the scope](docs/maintenance.md#inside-the-scope)).
- The registries of the in-process gates no longer grow with every distinct database the process ever opens (ORML-445,
  ORML-413). The gate of one database (`DatabaseGate`, about 1.15 KB per database with a 122-character key) and the SQLite
  single-writer gate (one `SemaphoreSlim` per file) were kept in a static dictionary for the life of the process, so a
  process that opens an unbounded number of distinct databases (a SQLite file per tenant or per request, PostgreSQL
  databases created and dropped) grew without bound, also after each context was disposed. Both registries now hold their
  gates weakly: a gate lives while a data source, a lease, an exclusive scope or a waiter uses its database and is reclaimed
  by the collector when none does, so one database never has two live gates and the entries held are bounded by about
  twice the largest number of databases in use at once since the last sweep, and the memory of a reclaimed gate is released
  when the garbage collector runs (a small entry of a reclaimed gate stays until an automatic sweep removes it, and the
  sweep runs when the entries reach twice those that stayed after the previous one, never fewer than 256). A read of an initialised
  `GatedDataSource.Gate` also no longer allocates (it allocated 64 bytes on every lease, owned write and writer-pass begin).
  No public member changes. An idle SQLite database's writer gate may be reclaimed between two writes and made again at the
  next one. See [Provider capabilities](docs/providers.md).
- A command of the SQLite connection keeps the `CommandTimeout` its caller assigned (ORML-362): the command made by
  `CreateCommand` used to replace it with the connection's lock wait whenever the text assigned after it started with `BEGIN`,
  `COMMIT`, `END` or `ROLLBACK`, so `cmd.CommandTimeout = 5; cmd.CommandText = "COMMIT"` (the timeout assigned first, the
  reverse of what an alphabetical object initializer gives) ran with the `Default Timeout`, and `0` (no limit) was lost the same
  way. A timeout the caller assigned is now kept, in either order, `0` included; a command with no assigned timeout, the
  driver's own transaction commands included, still takes the lock wait as before, so a migration unit's lock and statement
  timeouts are unchanged.
- A SQLite table rebuild changes the table it names when the database holds two tables whose names differ only by the case of a non-ASCII
  letter, such as `é` and `É` (ORML-442). SQLite folds ASCII case only, but the rebuild took the indexes and triggers of both for the
  table it rebuilt, so a call naming the later-declared twin failed with `index ... already exists` and rolled back; the indexes and
  triggers of a table are now matched with the same ASCII fold that finds the table, for `AlterColumn`, `AddColumn`, `AddForeignKey`,
  `DropForeignKey`, `AddConstraint`, `DropConstraint` and `ConvertForeignKeyAction` (see [Provider behavior during schema
  changes](docs/migrations.md#provider-behavior-during-schema-changes)). A rebuild now also refuses, by the name of the column and before any
  statement, a table whose catalogue lists a column that its stored definition, as the library reads it, does not name, where it used to
  copy fewer columns and lose the values of the missing one (ORML-390; the tokenizer part of that finding was fixed earlier). The catalogue's foreign key names and the index
  reconciliation (guard column, stored index) use the same ASCII fold. The
  `DropTrigger` limit inside a `Script` (the drop is planned before the statements of the same `Script` run, so it does not see a trigger
  that `Script` creates) stays and is now documented, with the later operation of the unit as the way out (ORML-406).
- `DevelopmentSchemaSync` no longer applies a one-to-one column to an existing table without its foreign key and unique index
  (ORML-357), no longer reports `NoOp` for a key that was removed from or added to an existing column (ORML-359), no longer adopts a table
  created after the observation (ORML-354) and no longer leaves the index and reconciliation receipts unrecorded after an
  interrupted baseline (ORML-355).
- PostgreSQL `RenameTable` (and its derived `Down`) no longer lets a relation named like a catalogue table earlier on the
  `search_path` stand in for the catalogue, and no longer renames a view,
  a materialized view, an index or a sequence as a table (ORML-387). The block reads the kind of the source (a table, a partitioned
  table and a partition rename; any other relation is refused by name and kind), locks that relation alone (`LOCK TABLE ONLY`, so its partitions and children are not locked) `ACCESS EXCLUSIVE`, checks that
  the name still belongs to the same relation and only then renames, with every
  catalogue name `pg_catalog`-qualified. A source that does not exist still fails with the engine's own error. A rename refused
  after the lock holds it until its unit rolls back, and the lock needs `UPDATE`, `DELETE` or `TRUNCATE` (or `MAINTAIN`) on the
  table, which a plain `ALTER TABLE ... RENAME` does not (an owner who revoked its own privileges must grant itself one first).
  See [Rename a table](docs/migrations.md#rename-a-table).
- `MigrationOps.Audit(MigrationContribution, ISqlProvider)` audits the nodes the runner runs (ORML-403): the nodes of `Plan` when
  `Plan` is set, otherwise the nodes of `Nodes`, and it invokes exactly one of the two declarations, once. A hand-built
  contribution that declared only `Plan` was audited as clean (`ReversibilityFinding.None`) even when its operations could not be
  inverted, and was then refused at revert; it now reports `DeclaredReversibleButNotInvertible` (or
  `DeclaredIrreversibleButInvertible`), as the same operations declared through `Nodes` always did. `MigrationContribution.For`
  and the `Of` overloads set both, so their findings do not change. A contribution with neither `Nodes` nor `Plan` (only
  `Render`) is still reported as `None`.
  A declaration that returns no list is refused with `ArgumentNullException`, as `Audit(IReadOnlyList<Node>, ...)`
  refuses it, and a `LockTimeout` or `StatementTimeout` that `Plan` declares out of range is refused naming the
  migration, as the runner refuses it.
- The refusal of a change to the library's own tables now holds for a wrapper of a shipped provider that reports another id (ORML-434): the owned-name
  rule was keyed on the provider id alone, so a caller-written `ISqlProvider` that wrapped `PostgresProvider`, forwarded its
  serializer, reported an id such as `postgres-wrapped` and forwarded no `Planner` could change the library's own tables through
  `MigrationRunner`. The rule
  is now the union of two rules, both read, the rule registered under the id the provider reports first and then the rule of the
  serializer it forwards: a provider whose `CreateSerializer()` returns the shipped PostgreSQL or SQLite serializer is held to that
  provider's names whatever id it reports and whether or not it forwards its planner, and a wrapper that reports the id of one
  shipped provider while it forwards the serializer of the other (`sqlite` over the PostgreSQL provider, `postgres` over the SQLite
  provider) is held to the names of both dialects. `LibraryOwnedObjectException` carries the id the wrapper reports. The serializer
  is made lazily, once per operation validated or compiled, and only for the first node the id rule leaves unnamed (none when the
  id rule names the node); a `CreateSerializer()` that throws stops validation with its exception. A provider that hands the runner a
  planner of its own (a wrapper that forwards `Planner`) is held to the same names by `MigrationRunner` before that planner, which
  validates for the provider it was made for, sees the operations, in `ApplyAsync`, `RevertAsync` and a run, and the refusal carries
  the id the wrapper reports. The limit stays for a provider whose
  serializer is a decorator over the shipped one, a serializer of its own, or null: it is not asked for names (the rule cannot
  know the names such a serializer writes), so `DdlCompiler.Validate` and `Compile` hold it by the id rule alone, refusing the
  names of a shipped id it reports and nothing otherwise, and a null serializer does not throw. The runner holds it the same way
  when the provider hands out no planner (the statement planner it builds validates with `DdlCompiler.Validate`): a decorator that
  forwards the planner of a shipped provider is also refused that provider's own names under any id it reports (stricter than
  validation, the safe direction); the refusal's `Provider` is the planner's provider id for a name only the planner's provider
  knows, and the wrapper's id for a name the id it reports
  also names. A plannerless wrapper still has no PostgreSQL run lock (the run
  is lock-free) but the history table is still created and read: forward `Planner` to keep the lock. See [migrations](docs/migrations.md#drop-a-trigger-or-a-function).
- Two names of one SQLite file now share one gate (ORML-446): a hard link used to key its own single-writer gate,
  database gate and admission slot, so two lanes could race one file under two keys. The key stays the canonical path; a
  name whose file exists now takes the key of the first name seen for that file. On Linux (glibc 2.28 or later, kernel
  4.11 or later) hard links are recognised, verified in CI, and bind mounts by the same read, not testable in CI. On
  Windows and macOS the file-id read is implemented from the platform documentation, not exercised in CI on this
  platform. Where the read is not available (musl (Alpine) and Bionic, BSD, a glibc before 2.28, a kernel before 4.11, a
  big-endian CPU, any other operating system, a host that cannot read a file id) the path key is kept, so a hard link is
  not recognised there. `DatabaseKeyOf` and the busy-error name of an alias are the first name's and depend on first use
  in the process; a read that fails falls back to the path key. Each first use of a data source reads the file identity:
  once for a name whose file does not exist; for a name whose file exists also once for each waiting name (at most 256)
  and again for the first name that waiting name resolves onto, up to 2 x 256 + 2 = 514 reads, and the call that
  registers the 256th file sweeps and reads every first name (257 reads when no name is waiting); there is no per-name cache. Not joined: two
  names both used before their file existed (R1), a first name whose file was replaced while an alias still reaches the
  old one (R2), a name dropped from the full waiting list (R3) and a name or a first name whose read failed once (R6).
  Not verified: any run on Windows, macOS volume formats other than APFS and network volumes, zero-access CreateFileW
  against the share modes of other handles, Windows long paths, bind mounts and inode behaviour off the file system CI
  mounts. See [SQLite concurrency](docs/providers.md#sqlite-concurrency).
- `IndexTerm.Collate` refuses a typed read at the call (ORML-412, S4): a Number or Boolean JSON key term and a custom field
  term have no text to collate, and the refusal used to come later, from `ToNode` inside `CreateIndex` or the migration, with the
  stack far from the cause and `Column` as the parameter name of an error about the order. `Collate` now throws the
  `ArgumentException` itself, naming `collation`; its message names the key, the column and the order of a JSON key term, and the field of a
  custom field term; a null collation (written `null!`, the parameter is not nullable) still clears the collation. `ToNode` keeps the refusal as the backstop for a term that `with { Lower = true }` or `with { Collation = ... }` made
  (its parameter name is now `Lower` or `Collation`, as the custom field refusal already was, not `Column`). `Lower` has no
  member of its own on a JSON term, so it is only reachable through the with-expression and stays refused by `ToNode`. Valid
  terms and every index text and identity are unchanged. See [migrations](docs/migrations.md#index-a-json-key-or-search-inside-a-document).
- PostgreSQL writes the inverted operator class by name and refuses one it does not know (ORML-412, S5): the class switch of
  the serializer ended in a default arm that wrote `gin_trgm_ops` for any value that was not the JSON path class, so an
  undefined `InvertedOperatorClass` (a hand-built node, or a member added later without an arm) would have been indexed as
  trigram text without a word. `TrigramText` now has its own arm and any other value throws a `NotSupportedException` naming
  the value. The text of both defined classes is unchanged.
- An index with no term is refused by name, before any statement (ORML-412, S9): the eight array overloads of `CreateIndex` and
  `CreateUniqueIndex` (`string[]` columns or `IndexTerm[]` terms, with or without a filter) compiled with no column (the unreleased method overload already threw at
  run time, see Breaking), and the engine answered `CREATE INDEX ... ()` with a syntax error in the middle of the unit. They now throw an `ArgumentException` naming the index
  and the argument (`columns` or `terms`), and a null array an `ArgumentNullException` with the same argument name (the four overloads without a
  filter named a LINQ `source` before; the four with a filter already named the argument). The node refuses the shape too, so a hand-built `CreateIndex`, a `ReconcileIndex` and a managed entity whose
  index declares no column are refused by `DdlCompiler` before any statement of the unit; an entity that is not managed still
  declares such an index and never creates it. No signature changed, so no compiled caller breaks; a caller that built an empty
  index passes a column, and one that caught the engine's error catches `ArgumentException`.
- SQLite: `Db.MovedFieldEquals` now uses an index over the same JSON key (`IndexTerm.JsonKeyOf` or a hand-made `orm_json_text` expression
  index) (ORML-412, S1): the statement writes the compared value as `+CAST(@p AS text)` (the unary plus goes before the text cast of any comparison with a JSON member read, on either side and for every operator, not only the equality), because SQLite gives `CAST(x AS text)` text affinity
  and a function result none, and then scans. Results, parameters and PostgreSQL are unchanged, and no index text, API or capability
  moves; a consumer that asserts the full SQLite text of this read sees the one character. The docs no longer say that `Db.MovedFieldContains`
  uses the index: a substring match uses no b-tree index on either provider. See [migrations](docs/migrations.md#index-a-json-key-or-search-inside-a-document).
- The SQLite decimal sum and average are exact beyond `decimal.MaxValue` and no longer round at scale > 0 (ORML-527):
  `orm_decimal_sum` and `orm_decimal_average` (the `Sum` of a decimal column and `AvgDecimal`) added `System.Decimal`
  values, so eight values of `9999999999999999999999999999` in a `decimal(28,0)` column threw `Value was either too
  large or too small for a Decimal` while PostgreSQL answered `79999999999999999999999999992`, and at scale > 0
  `System.Decimal` rescaled and rounded without an error (eight values of `99999999999999999999999999.99` gave
  `799999999999999999999999999.9`, not `...99.92`). They now add the digits exactly, with no range limit on the sum: the
  text of a sum keeps the largest scale written (`1.10` plus `2.20` is `3.30`, a zero has no sign), and the average is
  rounded once, half away from zero, to the stated scale (before, the quotient was cut to 28 significant digits and
  rounded a second time). Results inside the old range read as before, and an input that `decimal.Parse` refuses is
  refused as before: only a sum has no bound, never a value. A sum that a `decimal` cannot hold exactly is still
  ordered, compared and cast to text exactly in SQL. A typed read of it, or of a SQLite average with more digits than a
  `decimal` keeps, is now refused where SQLite returned it rounded with no error (`...999.9` for
  `799999999999999999999999999.92`): `AggregatesAsync` and a grouped `decimal` or `decimal?` read throw an
  `OverflowException`, and `ScalarAsync<decimal>` over such a SQLite text throws an `InvalidCastException`, as it does
  for any text that is no exact `decimal`. Past `decimal.MaxValue` the exception types are unchanged. A row mapper (a
  view row with a decimal `Sum` column) still reads through the SQLite driver's `GetDecimal`, which rounds.
  See [Grouped query behavior](docs/providers.md#grouped-query-behavior).
- `AvgDecimal` on PostgreSQL is the mean rounded once (ORML-527): the statement was `round(avg(x), scale)`, and
  PostgreSQL had already cut the quotient to about 16 significant digits, so the `numeric(28,0)` rows
  `100000000000000000`, `100000000000000000` and `100000000000000001` averaged to `100000000000000000.0000` at scale 4,
  not `100000000000000000.3333`. The statement is now `round(sum(x) * 1.000000000000000000000000000000000000000000000000
  / count(x), scale)`, wrapped in `trim_scale(...)` above scale 2; a consumer that asserts the PostgreSQL text of this term
  sees the change, and SQLite's statement is unchanged.
  **Upgrade note:** the mean now carries every digit up to the scale, so some PostgreSQL `AvgDecimal` typed reads now
  throw an `OverflowException` where they returned a value: a mean with more digits than a `decimal` holds (the rows
  `10`, `10`, `11` at scale 28). Read it with `CAST` to text in SQL, or name a smaller scale. At scale 2 a mean of about
  `7.9e26` or more with a decimal part also throws, although a `decimal` holds it. Above scale 2 the value comes without
  its trailing zeros (`1.5`, not `1.5000`): Npgsql 10.0.3 does not read some such means with them
  (`1000000000000000000000000.50000000` threw `IndexOutOfRangeException`).
- A large decimal sum is read on PostgreSQL (ORML-527): Npgsql 10.0.3 threw `IndexOutOfRangeException` on a sum of a
  `numeric(28,8)` column near `1e24` with a fraction. A sum over a column declared with scale 5 or more is now
  `trim_scale(COALESCE(SUM(...), 0))`, so it comes without its trailing zeros, and a view with such a column has a new
  definition. A column of scale 4 or less keeps its statement, and over a column of scale 1 to 4 two typed reads still
  fail: a sum with a decimal part of about `7.9e(28 - scale)` or more throws an `OverflowException` (also
  `8000000000000000000000000.5` at scale 4, which a `decimal` holds), and a sum that is a whole number of `1e28` or
  more can throw an `IndexOutOfRangeException`.

### Tests

- The write-model tests live in the two tiers: generator and runtime refusals on doubles in
  `tests/Unit/Neemle.OrmLite.Tests.Unit` (with a guard against a driver reference), the generated repositories against
  real SQLite and PostgreSQL in `tests/Integration/Neemle.OrmLite.Tests.Integration`.

### Dependencies

- `Neemle.OrmLite` now depends on Neemle.CSharpComposer 0.7.1 (was 0.5.0 in 0.1.0), which the generator renders
  through. The release notes of [0.6.0](https://github.com/neemle/cs-composer/releases/tag/v0.6.0),
  [0.6.1](https://github.com/neemle/cs-composer/releases/tag/v0.6.1) and
  [0.7.0](https://github.com/neemle/cs-composer/releases/tag/v0.7.0) list a parse nesting limit, parser and edit
  fixes, and, in 0.7.0, one formatter behind every render. The generator builds its documents and renders them, so no
  API change of these releases touches it; the generated code now comes in the 0.7.0 layout, a single untyped lambda
  parameter is written without parentheses (`e => e.Id`) and `value` is no longer written as `@value`. Neither changes
  what the code means. [0.7.1](https://github.com/neemle/cs-composer/releases/tag/v0.7.1) changes no library code
  (package icon, README and release-notes link only), so the generated code is the same as with 0.7.0.
- `Neemle.OrmLite` now depends on [Neemle.JsonLite](https://github.com/neemle/json.lite) 0.1.1 (new in this release; 0.1.0 of the
  ORM had no such dependency), the codec behind `[JsonColumn]` (ORML-309). The nuspec states a lower bound (0.1.1 or higher) and no
  upper bound, and excludes no asset of it: its generator and its build assets reach the consumer through the ORM package, which
  carries no copy of either. The library's build assets register `Neemle.OrmLite.JsonColumnAttribute` as a JsonLite root, so a
  consumer sets nothing. The version is a floor, not a pin (ORML-396): NuGet restores the lowest version that satisfies it, so a
  later JsonLite minor reaches a consumer only when the consumer or another package asks for it, and `scripts/PackCheck.cs`
  refuses a bracketed range or an exact pin in the nuspec; there is no package-level switch for JsonLite's generator, which
  reaches a consumer with no `[JsonColumn]` too, at a measured build-time difference within run-to-run noise and one byte of
  output. See [JSON columns](docs/build-properties.md#json-columns).

### Tests

- The dependency-rule self-test of `scripts/PackCheck.cs` gains two cases (ORML-396), a bracketed range and an exact pin of
  Neemle.JsonLite in the nuspec, each refused, so the floor-only policy is a guard and not only a convention.
- The strong-name key file is checked (ORML-432): `tests/Tests/Signing/PublicKeyBlobTests.cs` fails unless every `*.snk` of the
  repository is the 288-byte public key blob (RSA1, 2048 bits, exponent 65537) and `build/OrmLite.public.snk` is `OrmLitePublicKey`
  of `build/Signing.props` and the key of the built Runtime assembly, so a key pair cannot be committed unnoticed; its own cases
  refuse a 596-byte pair, a blob with the magic RSA2 and truncated, header-less and altered blobs. `docs/development.md` records
  what is known of the key and what is not evidenced about its origin, with the procedure to make a replacement. The compiler's
  CS8002 is no longer silenced for every project that imports `build/Signing.props`: it is silenced in the four projects that show it
  (Generator, Runtime, and the Unit and Integration test projects), each with the unsigned reference named.
- The package check compares the packed `Neemle.OrmLite.targets` and `.props` with `src/Core/assets` byte for byte, in place of a
  list of substrings (ORML-397). `JsonColumnBuildTests` has one row per shape the docs list as refused by JsonLite (`object`,
  `byte[]`, an interface, a multi-dimensional array, a dictionary with a non-string key, each `JSONLITE001`), one test pins every
  repeat of the JsonColumn root attribute name to `JsonCodecBinding.AttributeName`, and the message of `JsonColumns.Writer<T>` no
  longer says "or a Jsonb" (it accepts only a `T`) and names a null argument as `null` instead of throwing a `NullReferenceException`.

- Common table expressions, tree reads and row-lock wait policies are tested in the Unit tier (SQL goldens on
  doubles) and in the Integration tier (real SQLite and the PostgreSQL of `tests/compose.yaml`), each class on its
  tier's witness list.
- The goldens of generated C# (the generator golden and the `*.g.cs` entries of the corpus) are now compared as code:
  both sides are parsed with Roslyn and read as one run of tokens and trivia, which must match unit for unit: every
  token by kind and text, every directive and every inactive `#if` branch as its own tokens, every comment by its
  content with whitespace collapsed, each at its place. Only whitespace and line ends are ignored, and a verbatim `@` only
  where it cannot change the meaning. Composer promises equivalent code, not a fixed layout, so a different identifier,
  operator, keyword, literal, directive or comment, or one that moved, still fails and a formatting change passes. Regenerating keeps a
  golden that is still the same code. Every other corpus entry (SQL, diagnostics, dumps) is still compared as text.

### Added

- `UnitOfWork.BeginAsync(context, IsolationLevel level)` begins the unit of work with the chosen isolation level, which
  the driver receives as it is. Choosing a level is the capability `TransactionIsolation`, and
  `ISqlProvider.IsolationLevels` lists the levels the engine runs as themselves; any other level is refused with
  `CapabilityNotSupportedException` before any connection opens, and `Unspecified`, `Chaos` or an undefined value with
  `ArgumentOutOfRangeException`. PostgreSQL runs ReadCommitted, RepeatableRead and Serializable;
  SQLite runs Serializable. `BeginAsync(context)` is unchanged (ORML-129).
- `OrmContext.ForReads()` returns a context over a read replica for plain queries, configured with
  `OrmLite:ReplicaConnectionString` or `OrmLiteOptions.ReplicaDataSource` (PostgreSQL; the context owns a replica it
  opened from the connection string, and the caller keeps owning a data source it gave). Writes, DDL and migrations,
  `ForUpdate`/`ForNoKeyUpdate`, units of work, graph saves, orphan replacements, the generated entity writes,
  `Maintenance` and an advisory session lock on its data source through that context are refused
  before any connection opens, and a refused generated delete runs no `BeforeDelete` hook; the normal context is
  unchanged and is the read-after-write path. An unavailable replica fails the read with the driver's error (no
  fallback, no retry). On SQLite, or any provider that does not route reads, a configured replica is refused at
  `OrmLite.OpenAsync` (ORML-131).

### Fixed

- SQLite: the connection that switches a new file database to WAL when `OrmLite.OpenAsync` initializes the provider
  is opened outside the connection pool, so it no longer stays behind in the pool and makes the first
  `PRAGMA wal_checkpoint(TRUNCATE)` report busy while another connection holds the log. Ordinary leases keep the pool
  settings of the connection string (ORML-154).

## 0.1.0

The first public release. The API, the emitted code shape, the runtime type names and the namespaces may change in any
0.x release.

- Attribute-driven mapping with a source generator for entities, repositories and schema migrations.
- Soft delete and a row history that records who changed what.
- Typed queries written as lambdas, on PostgreSQL and on SQLite, with a capability table per provider.
- Every assembly carries the package version; the packages carry XML documentation files, embedded debug
  information, Source Link and a package icon.

### Breaking changes

Rename. The root namespace, the package ids and the assembly names are now `Neemle.OrmLite`: the packages are
`Neemle.OrmLite`, `Neemle.OrmLite.Sqlite` and `Neemle.OrmLite.Postgres`, the assemblies are `Neemle.OrmLite.Runtime`,
`Neemle.OrmLite.Sql` and the provider assemblies, the namespaces are `Neemle.OrmLite`, `Neemle.OrmLite.Sql`,
`Neemle.OrmLite.Sqlite`, `Neemle.OrmLite.Postgres` and `Neemle.OrmLite.Nodes`, and the generated code lives in
`Neemle.OrmLite.Generated`. Migration: replace the prefix `Neemle.Orm.Lite` by `Neemle.OrmLite` in package references,
`using` directives, `InternalsVisibleTo` names and any text that names a type of the library. Nothing else changes: type
and member names, the `OrmLite*` settings and MSBuild properties, the capability manifest names and every generated
statement are the same. There is no shim and no package under the old ids, because the earlier development packages were never published.

The core (`Neemle.OrmLite`) no longer carries any PostgreSQL text, type, id or hash input: every provider speaks
through `ISqlProvider`, and the legacy PostgreSQL dialect path that ran beside it is gone. These changes are made
without `Obsolete` shims, because the earlier development packages were never published.

Removed or changed public API:

- Migration host. `MigrationRunner.LockKey`, `MigrationRunner.LockMigrations()` and
  `MigrationRunner.UnlockMigrations()` are removed. The exclusive run lock and the history table bootstrap now come
  from the provider's planner: `MigrationRunPlan` and `IMigrationPlanner.PlanRun(ISqlProvider)` are added (the default
  is a lock-free plan), and `StatementPlanner` is public. The PostgreSQL package owns the advisory lock key.
- Actor stamp. `DbActor.StampStatement`, `DbActor.StampAsync` and `OrmLiteSettings.StampStatement` are removed. The
  statement that stamps the acting user is written by the provider and run through `ISqlProvider.StampActorAsync`.
- Dialect path. `ISqlDialect`, `PgDialect`, `IDdlDialect` and `PgDdlDialect` are removed, and `OrmContext` is created
  with `OrmContext(DbDataSource, ISqlProvider)` only (the dialect parameter and `OrmContext.Dialect` are gone).
  `MigrationBuilder()`, `MigrationBuilder(IDdlDialect)` and `MigrationBuilder.Operations` are removed; use
  `MigrationBuilder(ISqlProvider)` and `Render(ISqlProvider)`. `TableBuilder()` and `TableBuilder(IDdlDialect)` are
  removed and `TableBuilder(ISqlProvider)` is added. `SoftDeleteSql.SetClause` and `SoftDeleteSql.LiveTerm` take an
  `ISqlProvider`. `Jsonb.ColumnType` and `Jsonb.EmptyDocumentDefaultSql` are removed; the provider writes the type and
  the empty-document default.
- Provider ids and history DDL. `ProviderRegistry.PostgresId` is removed. `RowHistoryDdl.Preamble` is now a method
  taking an `ISqlProvider`, `RowHistoryDdl.Reconcile(ISqlProvider, tables)` takes the provider, `RowHistoryDdl.SetHash`
  needs no provider, and `RowHistoryDdl.SetHash(string actorSetting, tables)` is added.
- Catalog. The `PostgresCatalog` constructor takes the provider as its first argument:
  `PostgresCatalog(ISqlProvider, DbConnection, DbTransaction?)`. Use `ISqlProvider.CreateCatalog` rather than the
  constructor.

Behaviour changes:

- Refusing a capability that a provider does not support now throws `CapabilityNotSupportedException` (it still derives
  from `NotSupportedException`, so a `catch (NotSupportedException)` keeps working). Its message names the provider, the
  capability, the operation and the table, and is no longer worded by the dialect; code that matches the message text
  needs updating.
- The message of the refusal of a null value in `Db.JsonArrayContainsString` no longer names a PostgreSQL function.
- The migration identity is the same on every provider and whichever packages are loaded. The versions
  `9900_orm_index_reconcile_*` and `9900_orm_history_reconcile_*` are renamed (their hashes are computed from the
  declarations, not from rendered PostgreSQL text). On every existing PostgreSQL database the index reconcile and the
  history install therefore run once again on upgrade; both are idempotent, and each records one new row in
  `schema_migrations` beside the old one. A non-default actor setting (`OrmLiteSettings.ActorSetting`) is now part of
  the history version, so changing it installs the history function again. SQLite databases already used this form.
