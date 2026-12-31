# Neemle.OrmLite demo

You have a C# class and you want rows going in and out of a database. You add one package, put attributes on the
class, and it works: no server to start, no SQL to write, no connection plumbing. This folder is that, end to end,
in a few small files. It runs on SQLite with nothing to set up, and on PostgreSQL by changing one block of
configuration.

## Run it

You need the .NET 10 SDK or a later one. From the repository root:

    dotnet pack Neemle.OrmLite.slnx -c Release -o artifacts -m:1
    dotnet run --project demo

The first command builds the three packages into `artifacts/`, a local feed that the root `nuget.config` names. The
demo restores them exactly as a consumer would (it references packages, never the library projects), creates a
throwaway SQLite database in a temporary folder, runs, removes the folder, and its last line is `demo ok`.

## The same demo on PostgreSQL

The demo reads one block of `appsettings.json` with `OrmLiteOptions.Load()`, which needs no package beyond the library:

    { "OrmLite": { "Provider": "sqlite" } }

Change it to name PostgreSQL and its credentials. Nothing else changes, because the demo code never names a
database. Environment variables override the file, so you can do it without editing anything:

    docker compose -f demo/compose.yaml up -d --wait
    OrmLite__Provider=postgres OrmLite__Host=localhost OrmLite__Port=55432 OrmLite__Username=postgres OrmLite__Database=postgres dotnet run --project demo
    docker compose -f demo/compose.yaml down -v

`compose.yaml` starts a throwaway PostgreSQL (the `neemle/pg.lite:19` image, which has no shell: its health check is the
server's own `postgres --healthcheck`) with trust authentication, published on 127.0.0.1:55432 only. To use a
database you already have, put its settings in the block (or in `OrmLite__ConnectionString`).

Both providers print `demo ok`. A provider that is missing from the project is a start-up error that names the package
to add, and there is no default provider.

## How to read the demo

The demo prints chapters 1 to 18, with the graph chapter 16a and the foreign-key chapter 16b between 16 and 17 and
the entity-write chapters 17a to 17d, the typed JSON column chapter 17e, the hierarchy chapter 17f, the row-lock
wait chapter 17g, the mapping-shapes chapter 17h, the constraint-violation chapter 17i, the partial-index
chapter 17k, the rename-and-sequences chapter 17l, the typed-statement chapter 17m, the object-comment chapter 17n, the stored-objects chapter 17o, the foreign-key-actions chapter 17p, the JSON-key index chapter 17q, the alter-column chapter 17r, the constraint-guards chapter 17s, the admission-queue chapter 17u, the check-constraints chapter 17v, the set-based data chapter 17w, the insert-from-select chapter 17x, the unique-constraints chapter 17y, the table-read chapter 17z the custom-fields chapter 17aa and the sharding chapter 17ab between 17 and 18, and then `demo ok`.
Each number is a chapter. Source comments explain the library features and steps that are not obvious.
This section gives a reading order for someone who has not seen the library.

The separately selected [graph-save chapter](#save-an-explicit-graph) uses the same project to demonstrate atomic
related writes. Invoke it with `graph-save sqlite` or `graph-save postgres`; it is not part of the default numbered run.

The opt-in maintenance chapter demonstrates [checkpoint](#checkpoint-a-scratch-database),
[VACUUM](#vacuum-a-scratch-database) and the [combined write case](#run-all-three-writing-maintenance-operations)
on both providers.

The [connections chapter](#try-transaction-isolation-and-replica-reads) uses the same project and ledger model
to demonstrate explicit isolation and replica routing.

## Try transaction isolation and replica reads

The [connections case](ConnectionDemo.cs) uses the [ledger account model](Ledger.cs) and the same
[entry point](Program.cs) as the numbered demo. It reads a row inside a real Serializable transaction and
checks that both providers refuse Snapshot isolation. The numbered run also checks isolation.

The PostgreSQL case opens two throwaway databases on the configured server, gives the same account key a
different value in each, and checks that `ForReads()` sees the replica value and refuses a unit of work.
The SQLite case checks the replica configuration refusal and then reads the account on its regular connection.
Exit zero and `connections chapter ok; scratch removed` require all checks and scratch cleanup to succeed.

From the repository root, [build the local packages](#run-it) and use these commands. Start the throwaway
PostgreSQL server using the [PostgreSQL setup above](#the-same-demo-on-postgresql) before running its case.

```sh
dotnet run --project demo -c Release -p:DemoTfm=net10.0 -- connections sqlite
export ORMLITE_GRAPH_POSTGRES='Host=localhost;Port=55432;Username=postgres;Database=postgres'
dotnet run --project demo -c Release -p:DemoTfm=net10.0 -- connections postgres

dotnet publish demo -c Release -p:DemoTfm=net10.0 -r linux-arm64 -p:PublishAot=true -o artifacts/connections
./artifacts/connections/OrmLiteDemo connections sqlite
./artifacts/connections/OrmLiteDemo connections postgres
```

For .NET 11, use its SDK and set `DemoTfm=net11.0` in both commands. Choose the NativeAOT runtime identifier
that matches the machine running the binary.

### Order of reading

1. **`Program.cs`**: the whole program in one screen, and the roadmap of chapters in its header comment. Read it first.
2. **`Note.cs`**: the smallest entity (attributes, indexes, one explicit migration). Chapters 1 to 4 use it.
3. **`Trash.cs`**: soft delete and the restore that is refused by name (chapters 5 and 6).
4. **`Tracker/Entities.cs`**: the four entities of the tracker and how they relate, with a diagram.
5. **`Tracker/Migrations.cs`**: how the schema changed, version by version, and why the versions run in that order.
6. **`Tracker/Chapters.cs`**: chapters 8 to 16, each with a heading comment (purpose, what to notice, what it prints,
   what differs between SQLite and PostgreSQL). **`Tracker/Views.cs`** goes with chapter 14.
7. **[Graph/GraphChapter.cs](Graph/GraphChapter.cs)**: chapter 16a loads an explicit graph; its three models and
   [fixture](Graph/GraphFixture.cs) show the declarations, seed data and cleanup.
8. **[ForeignKeys/ForeignKeyChapter.cs](ForeignKeys/ForeignKeyChapter.cs)**: chapter 16b uses an opted-in foreign key;
   its [parent](ForeignKeys/ForeignKeyParent.cs) and [child](ForeignKeys/ForeignKeyChild.cs) show the declarations.
9. **`Ledger.cs`** (chapter 17: exact decimals and a transfer in a unit of work) and **`SlowQueryReport.cs`** (chapter 18:
   seeing the SQL the library ran). **`ScratchDatabase.cs`** is housekeeping: it makes and removes the temporary
   SQLite file.
10. **[EntityWrites.cs](EntityWrites.cs)** (chapters 17a to 17d): a composite key, a database-generated key, a row
    version that refuses a stale save, and lifecycle hooks around the generated writes.
11. **[Mapping/MappingChapter.cs](Mapping/MappingChapter.cs)**: chapter 17h stores an embedded value object, a
    single-table family and an externally mapped attribute-free class; [the models](Mapping/MappingModels.cs) show the
    `[Embedded]`, `[SingleTable]`/`[Variant]` and `[ExternalMapping]`/`[ExternalColumn]` declarations.

Each chapter of `Tracker/Chapters.cs` opens with a heading comment that says what it shows and what differs per
provider; read it beside the chapter's code.

### What to run

    dotnet pack Neemle.OrmLite.slnx -c Release -o artifacts -m:1     # once, from the repository root
    dotnet run --project demo                                         # SQLite: no setup

Read the printed lines against the table below. A chapter that prints its lines and still goes wrong shows up only at the
end: the last line is `demo FAILED` and the exit code is 1, because every chapter returns whether its read-back values
were the expected ones. On PostgreSQL (see above) the lines are the same except the provider id in line 1, the user id
in line 7 (random on every run), and the statement counts and timings in line 18.

The demo expects a **fresh database** on every run. It writes rows that later chapters rely on, and some chapters change
what earlier ones check: chapter 8 expects the first project's JSON settings to be `{}` (chapter 13 rewrites them) and
chapter 14 expects the view as migration `0280` defined it (it replaces it). The SQLite run makes a new file each time
and the compose file makes a new database each time you bring it up.

### What each chapter proves

- **Chapter 1** (`Program.cs`): one call opens the provider named in the settings and creates or upgrades the schema.
  See [Migrations](../docs/migrations.md).
- **Chapter 2** (`Note.cs`, `Program.cs`): an explicit migration runs between the generated ones, and inserts an object,
  not SQL.
- **Chapter 3, 4** (`Program.cs`): generated insert, update, get and delete, and a lambda query run by the database. See
  the [SQLite quickstart](../docs/quickstart.md).
- **Chapter 5, 6** (`Trash.cs`): a deleted row is kept and hidden, and a restore is refused by name because the entity
  keeps no row history. See "Soft delete and the refused restore" below.
- **Chapter 8** (`Tracker/Migrations.cs`, `Tracker/Chapters.cs`): a schema changed by hand-written migrations on tables
  that hold rows keeps its data and reaches the expected shape, read from the database catalog.
- **Chapter 9** (`Tracker/Chapters.cs`): several statements commit together or not at all: a refused change and an
  exception both leave nothing behind.
- **Chapter 10** (`Tracker/Chapters.cs`, `Note.cs`): a descending composite index is written per provider from one typed
  call; attributes create indexes with a direction; a unique index refuses a duplicate.
- **Chapter 11** (`Tracker/Chapters.cs`): count, sum, min, distinct count and filtered counts come from one statement.
- **Chapter 12** (`Tracker/Chapters.cs`): a selection three levels deep over foreign keys is one statement of nested
  `EXISTS`.
- **Chapter 13** (`Tracker/Chapters.cs`): a JSON column can be filtered, ordered and changed in place on both providers.
- **Chapter 14** (`Tracker/Views.cs`, `Tracker/Chapters.cs`): a view is defined with a typed query, created by a
  migration, read like a table, replaceable, hash-checked and read-only.
- **Chapter 15** (`Tracker/Chapters.cs`): deleting a team removes its projects, items and comments through three
  cascading foreign keys.
- **Chapter 16** (`Tracker/Chapters.cs`): `GROUP BY`, `HAVING` and ordering by an aggregate, with typed results,
  including over a filter that is two nested subqueries.
- **Chapter 16a** ([Graph/GraphChapter.cs](Graph/GraphChapter.cs)): requested Books, Tags and nested Editor for two
  paged authors, with exact membership, shared identity and an explicit row-budget refusal. See
  [Requested graphs](#requested-graphs-chapter-16a) below.
- **Chapter 16b** ([ForeignKeys/ForeignKeyChapter.cs](ForeignKeys/ForeignKeyChapter.cs)): a named generated FK,
  nullable updates, orphan insert/update refusal and physical parent deletion with `SetNull`. See
  [Generated foreign keys](#generated-foreign-keys-chapter-16b) below.
- **Chapter 17** (`Ledger.cs`): exact decimals, a row lock and a transfer that is all or nothing.
- **Chapter 17e** ([JsonColumns.cs](JsonColumns.cs)): a JSON column read and written as a typed property through the
  built-in Neemle.JsonLite codec. See [Typed JSON columns](#typed-json-columns) below.
- **Chapter 17f** (`Hierarchy.cs`): a tree stored as one parent column, read below a row and above it with one
  `WITH RECURSIVE` statement each, ordered by depth then key and bounded by `maxDepth`; and a query named with `AsCte`
  and read with `db.Query(cte)`.
- **Chapter 17k** ([PartialIndexDemo.cs](PartialIndexDemo.cs)): a migration creates a unique index that covers only the
  rows matching typed `IndexCondition` values; a second live row with a slug is refused, an archived one with it is
  accepted, and the revert drops the index. See [Partial indexes](../docs/migrations.md#partial-indexes).
- **Chapter 17l** ([RenameAndSequencesDemo.cs](RenameAndSequencesDemo.cs)): a migration renames a table with
  `RenameTable` and the revert renames it back, the rows kept; a migration creates a sequence with `CreateSequence`, its
  values are drawn with `NextValueAsync` and `NextValuesAsync`, and the revert drops it, on PostgreSQL and on SQLite. See
  [Rename a table](../docs/migrations.md#rename-a-table) and
  [Sequences](../docs/migrations.md#sequences).
- **Chapter 17n** ([ObjectComments.cs](ObjectComments.cs)): a table and a column carry a comment, set, replaced and removed
  with typed calls on the migration builder and read back through the schema catalog on PostgreSQL; SQLite stores none,
  so the same call is refused by name before any statement.
- **Chapter 17o** ([StoredObjectsDemo.cs](StoredObjectsDemo.cs)): a trigger (and on PostgreSQL the function it runs), made
  through the driver, is dropped by name with `DropTrigger` and `DropFunction`; dropping what is gone is a no-op by
  default, and SQLite refuses `DropFunction` by capability before any statement. See [Drop a trigger or a function](../docs/migrations.md#drop-a-trigger-or-a-function).
- **Chapter 17p** ([ForeignKeyActionsDemo.cs](ForeignKeyActionsDemo.cs)): `AddForeignKeyWithActions` with `ReferentialAction.SetNull`
  and `Cascade`, and a key over two columns given as lists: a deleted parent sets its children's key to NULL, a row that
  matches only half of the key is refused, and deleting one pair deletes its lines over both columns.
- **Chapter 17q** ([JsonKeyIndexDemo.cs](JsonKeyIndexDemo.cs)): a migration indexes one member of a JSON document with
  `IndexTerm.JsonKeyOf`, and a read on that member is planned against the index; then an inverted index for containment,
  created as `jsonb_path_ops` on PostgreSQL and refused by name on SQLite. See
  [Index a JSON key](../docs/migrations.md#index-a-json-key-or-search-inside-a-document).
- **Chapter 17r** ([AlterColumnDemo.cs](AlterColumnDemo.cs)): a migration widens a column of a table that holds rows and
  gives it a default; the rows keep their values and a new row takes the default. A not-null rule over a NULL is refused
  by the database and changes nothing, and a type change the two providers would not store alike is refused by name. See
  [Change a column](../docs/migrations.md#change-a-column).
- **Chapter 17s** ([ConstraintGuardsDemo.cs](ConstraintGuardsDemo.cs)): a foreign key is added with `ifNotExists` and
  dropped with `ifExists`; the same migration body applied again as a later version changes nothing, the library's own
  catalogue decides it, and a drop without `ifExists` of a key that is not there is the database's error. See
  [Conditional constraints](../docs/migrations.md#conditional-constraints-add-if-absent-drop-if-present).
- **Chapter 17u** ([AdmissionQueueDemo.cs](AdmissionQueueDemo.cs)): four flows queue behind the one held lease (SQLite
  allows one connection per database by default; on PostgreSQL the chapter sets `OrmLite:Admission:Request:MaxActive=1`);
  one of them is cancelled and leaves the queue alone, the others run one at a time in the order they arrived, and a
  checkpoint and an Ops-lane read run while the slot is held. The demo's own SQLite context states a larger limit
  (`Program.cs`), because other chapters hold a connection and ask the same context for another one, which the default
  would make wait; the chapter shows the default on a second context over the same file. See
  [Admission queue](../docs/configuration.md#admission-queue).
- **Chapter 17v** ([CheckConstraintsDemo.cs](CheckConstraintsDemo.cs)): CHECK constraints are typed calls: `CreateTable` declares a
  named check on a column (`ColumnCheck`) and one at the table level (`Check`), and `AddCheckConstraint` adds one to a table that holds
  rows (rebuilt on SQLite, native on PostgreSQL); a row that breaks a check is the database's refusal and a NULL condition is
  accepted, rows that already break the condition stop the add and change nothing, the guarded add applied again changes
  nothing, and `DropCheckConstraint` drops a check by name and refuses the name of a unique constraint. See
  [CHECK constraints](../docs/migrations.md#check-constraints).
- **Chapter 17w** ([UpdateDataDemo.cs](UpdateDataDemo.cs)): a migration changes and removes rows by a condition with no SQL
  text: `UpdateData` sets columns from typed terms for the rows a `ColumnPredicate` is true for (a row for which the
  condition is NULL is left alone, and two columns swap because the right-hand sides read the row as it was) and
  `DeleteDataWhere(table, where)` removes them, each as one statement of the unit; the condition is required, `Always()` touches
  every row on purpose, a table the library keeps for itself is refused by name, and a hostile title is only data. See
  [Change or remove rows by condition](../docs/migrations.md#change-or-remove-rows-by-condition).
- **Chapter 17x** ([InsertSelectDemo.cs](InsertSelectDemo.cs)): a migration fills a table from other tables by name with no SQL
  text and no entity class: `InsertSelect` takes a `SelectSource` (one aliased table, inner and left joins on a condition, typed
  terms, a filter, `Distinct()`); a left join keeps the person with no team, `Distinct()` inserts people who share a city once,
  `NewUuid()` gives every row its own id, a key that exists is skipped when the same body is applied again, the typed
  statement reports the rows inserted, and a table the library keeps for itself is refused by name. See
  [Insert rows from a select](../docs/migrations.md#insert-rows-from-a-select).
- **Chapter 17y** ([UniqueConstraintsDemo.cs](UniqueConstraintsDemo.cs)): a composite `PrimaryKey` and a named multi-column `Unique`
  are declared in `CreateTable`, and `AddUniqueConstraint` adds one to a table that holds rows (rebuilt on SQLite, native on
  PostgreSQL): a repeated pair or tuple is refused, rows that already repeat the tuple stop the add and change nothing, and the
  guarded add applied again changes nothing. See
  [Table constraints: UNIQUE and composite keys](../docs/migrations.md#table-constraints-unique-and-composite-keys).
- **Chapter 17z** ([TableReadDemo.cs](TableReadDemo.cs)): every column of a table known only by its name at run time is read with no
  entity class and no SQL text: `ReadTableAsync` takes the name and typed options (a `ColumnPredicate`, an order by column names,
  a `Limit`) and returns `TableRow`s over a `TableSchema`, each value of the provider's documented CLR type (an exact `decimal`,
  a `Jsonb` document, NULL as `null`); `StreamTableAsync` is the same read one row at a time, a unit of work sees its own
  uncommitted row, and the library's own table, an absent table and an unknown column are refused by name before the data
  statement runs. See [Read a table by name](../docs/queries.md#read-a-table-by-name).
- **Chapter 17aa** ([CustomFieldsDemo.cs](CustomFieldsDemo.cs)): an entity with a `CustomFields` property keeps fields the
  application defines in one hidden JSON column. The chapter sets a string, an int, a decimal (`1.50` keeps its scale), a date,
  a list and a nested `JsonLiteValue`, reads them back typed, changes one key at a time with `SetCustomField` and
  `RemoveCustomField` (the other keys stay), and shows a read that does not fit and a bad field name refused by name. A second
  line filters and orders customers by a field with `Db.CustomField<T>`, `Db.CustomFieldHas` and `Db.CustomFieldContains`, a
  field that is absent or of another kind reading as `NULL`. A third line indexes two of the fields in a migration with
  `IndexTerm.CustomFieldOf<T>` and shows the reads planned over the indexes. See [Custom fields](#custom-fields-chapter-17aa) below.
- **Chapter 17ab** ([ShardingDemo.cs](ShardingDemo.cs), model [ShardOrder.cs](ShardOrder.cs)): rows of one table spread over
  two SQLite files. See [Sharding (chapter 17ab)](#sharding-chapter-17ab) below.
- **Chapter 18** (`SlowQueryReport.cs`): every statement the library ran reaches a sink you supply, with its text and
  duration, and no parameter values.

### Words the comments use

- **Entity**: a class with `[Table]`, mapped to a table. The generator writes a repository for it, `<Entity>Orm`.
- **Managed**: `[Table("x")]` (the default) means the generated baseline migration creates the table.
  `Managed = false` means the table is created by a migration you write; the tracker entities are declared that way
  because their schema has a history (`Tracker/Entities.cs` says why).
- **Migration**: a version of the schema. The generator writes a baseline (`0000_...`) and the indexes (`0001_...`); your
  `[Migration]` classes are the others (`0100_...`, `0200_...` to `0280_...`); versions run in ordinal order, once each.
- **Node tree**: how the library holds a statement before a provider writes it as SQL. Nothing in the demo is SQL text.
- **Capability**: whether a provider does something natively (`Native`), with the same meaning by other means
  (`Emulated`) or not at all (`None`, which is refused by name). The comments name the capability where a chapter
  differs between SQLite and PostgreSQL; see the [provider capability table](../docs/providers.md).
- **Unit of work** (`UnitOfWork`): one connection and one transaction; `CommitAsync()` keeps it, leaving without it
  undoes it.

### The settings file, key by key

`appsettings.json` cannot hold comments, so this is its commentary. The file is the `OrmLite` block that
`OrmLiteOptions.Load()` reads; `OrmLite__*` environment variables override it setting by setting.

| Key | Value in the demo | Meaning |
| --- | --- | --- |
| `OrmLite:Provider` | `"sqlite"` | which database to use; there is no default, and the provider's package must be referenced. `"postgres"` is the other value |
| `OrmLite:Diagnostics:StatementLevel` | `"Debug"` | report every statement to the sink at this level; `"None"` (the default) reports none. Chapter 18 shows what arrives |
| `OrmLite:Diagnostics:SlowThresholdMilliseconds` | `5` | a statement that took at least this many milliseconds is flagged `Slow` (and reported at the slow level, `Warning` by default); `0` switches it off |

There is no `Path`, so on SQLite `ScratchDatabase.cs` makes a temporary file. The other settings the block accepts are
`ConnectionString`, `Url`, `Host`, `Port`, `Database`, `Username`, `Password`, `Path`, `Pooling`, `MaxPoolSize`, `MinPoolSize`,
`ApplicationName`, `CommandTimeoutSeconds` and `BusyTimeoutSeconds`; the pool and timeout settings are shown by the
[pool chapter](#pool-and-timeout-settings-pool-chapter). The `Diagnostics` block takes further settings (see [SQL diagnostics](../docs/diagnostics.md)). The sink itself is code, not a setting, which is why `Program.cs` assigns `options.Diagnostics.Sink`
before opening the database: asking for reports with no sink is a start-up error. `compose.yaml` carries its own
comments.

### Pool and timeout settings (pool chapter)

[PoolDemo.cs](PoolDemo.cs) binds `MaxPoolSize`, `MinPoolSize`, `ApplicationName` and `CommandTimeoutSeconds` from
settings and shows what each provider does with them. Run it from the repository root after the pack step above:

    dotnet run --project demo -- pool sqlite       # no setup: the command timeout is the busy wait; MaxPoolSize is refused
    ORMLITE_GRAPH_POSTGRES='Host=127.0.0.1;Port=55432;Username=postgres' dotnet run --project demo -- pool postgres

On PostgreSQL it opens two option sets with `MaxPoolSize` 2 and 4 and shows that each pool fills at its own size, that
the server reports the `ApplicationName` that was set, and that a keyword set both as an option and in the connection
string is refused by name. The last line is `pool chapter ok` or `pool chapter FAILED` (exit code 1). See
[Configure the connection](../docs/configuration.md#pool-and-timeout-options).

### Connection URLs (url chapter)

[UrlDemo.cs](UrlDemo.cs) opens the database from one `OrmLite:Url` setting instead of a connection string or the discrete
keys. Run it from the repository root after the pack step above:

    dotnet run --project demo -- url sqlite        # no setup: a sqlite: URL with mode and cache, and the refusals
    ORMLITE_GRAPH_POSTGRES='Host=127.0.0.1;Port=55432;Username=postgres' dotnet run --project demo -- url postgres

It shows the options of the URL taking effect (the database file, `application_name`, `schema`), a URL beside `Path` or
`Host` refused by name, and a query option that is not mapped refused by name, with the password of the URL absent from
the message. The last line is `url chapter ok` or `url chapter FAILED` (exit code 1). See
[Connection URLs](../docs/configuration.md#connection-urls).

## The whole idea

1. Add the packages. A provider package brings the core with it; this demo references both providers so the block
   above can name either.

       dotnet add package Neemle.OrmLite.Sqlite --version 0.1.0

   The command installs the public release. This repository’s demo uses packages packed into `artifacts/`.

2. Describe the table by decorating a class (`Note.cs`).

       [Table("notes")]
       [Index("title", Unique = true)]
       public sealed class Note
       {
           [Key] public Guid Id { get; set; }
           public string Title { get; set; } = "";
           public string Body { get; set; } = "";
           public int Stars { get; set; }
       }

3. Open the database and create or upgrade the schema (`Program.cs`).

       await using var db = await OrmLite.OpenAsync(OrmLiteOptions.Load());
       await db.MigrateAsync();

4. Use it. Every table gets a generated `NoteOrm` class.

       await NoteOrm.InsertAsync(db, note);
       var liked = await NoteOrm.Query(db).Where(n => n.Stars >= 3).OrderBy(n => n.Title).ToListAsync();
       await NoteOrm.DeleteAsync(db, note.Id);

## What the demo shows

| Step | What happens |
| --- | --- |
| 1 | the provider named in the block is opened and the generated migrations create the table and its index |
| 2 | `WelcomeNote`, an explicit reversible `[Migration]`, seeds a row with the typed `InsertData` of an object (and removes it with `DeleteData`): no SQL |
| 3 | insert, update, read back and a lambda query |
| 4 | delete, then the row is gone |
| 5 and 6 | soft delete of a `Draft`, and its restore refused by name |
| 8 | a tracker schema (`Tracker/`) that was built and changed by nine migrations: new columns with defaults, a rename, foreign keys added to tables that hold rows, indexes added and dropped, read back from the catalog |
| 9 | a unit of work of several statements: commit, a refused commit that rolls back, a failure partway |
| 10 | indexes: `[Index]` on `Note` (a descending property index and a composite one, read back from the catalog with their direction), a composite index with a descending column through `IndexTerm` as each provider writes it, and a unique composite index |
| 11 | count, sum, min and filtered counts in one statement over the whole result |
| 12 | a selection across four tables through nested `Db.Exists`, one statement |
| 13 | JSON: key filters, array membership, ordering by a key, in-place merge and increment |
| 14 | views: a `[View]` entity defined by a typed query, created by a migration, read like a table, replaced and dropped (`Tracker/Views.cs`) |
| 15 | `ON DELETE CASCADE` through three foreign keys |
| 16 | a report in database-side groups: per status with `HAVING` and ordering by the sum, per project, and per status for the teams of a region through two nested subqueries |
| 16a | a finite typed graph over two paged authors: Books, Tags and Books → Editor, plus overflow without a partial returned list ([Graph/GraphChapter.cs](Graph/GraphChapter.cs)) |
| 16b | a fresh generated FK: exact catalog name/endpoints/action, nullable writes, orphan refusal and physical `SetNull` ([ForeignKeys/ForeignKeyChapter.cs](ForeignKeys/ForeignKeyChapter.cs)) |
| 17 | a ledger of decimal accounts: a transfer in one unit of work, an overdraft refused (`Ledger.cs`) |
| 17a | a composite key `[Key(Order = n)]`: get, update and delete take the whole key; siblings sharing one part are untouched ([EntityWrites.cs](EntityWrites.cs)) |
| 17b | `[Key, DatabaseGenerated]`: the database numbers the rows and the insert sets the number on the entity ([EntityWrites.cs](EntityWrites.cs)) |
| 17c | `[Version]`: of two editors of one version the second save throws `OptimisticConcurrencyException` and changes nothing ([EntityWrites.cs](EntityWrites.cs)) |
| 17d | `db.Subscribe(...)`: lifecycle hooks in order; a Before hook stamps the row and refuses an empty text before any SQL ([EntityWrites.cs](EntityWrites.cs)) |
| 17e | `[JsonColumn]`: a record and a list stored as JSON through the built-in Neemle.JsonLite codec, replaced with `Set` and found with `Db.JsonKeyEquals` ([JsonColumns.cs](JsonColumns.cs)) |
| 17f | a tree in one parent column: everything below a row and the path above it, one `WITH RECURSIVE` statement each, and a named read (`AsCte`, `db.Query(cte)`) filtered like a table ([Hierarchy.cs](Hierarchy.cs)) |
| 17g | one transaction holds an account row while another tries `NOWAIT` or `SKIP LOCKED` on PostgreSQL. SQLite reads the row with the default policy and refuses both explicit alternatives ([RowLockWaitDemo.cs](RowLockWaitDemo.cs)) |
| 17h | mapping shapes: an embedded `Address` filtered on a leaf and cleared to null, a single-table alert family read polymorphically and per variant, and an attribute-free class mapped from outside ([Mapping/MappingChapter.cs](Mapping/MappingChapter.cs)) |
| 17j | limits a migration declares on its builder (`LockTimeout`, `StatementTimeout`): one that fits is applied and recorded; one that must change a row another transaction holds gives up after its lock timeout, is rolled back and leaves no `schema_migrations` row ([MigrationTimeoutDemo.cs](MigrationTimeoutDemo.cs)) |
| 17i | `ConstraintViolationException`: a duplicate composite key, a null in a required column, a foreign key without its parent and a check constraint each refuse a write and are caught as one exception whose `Kind` names the constraint; SQLite reports the kind only ([ConstraintViolations.cs](ConstraintViolations.cs)) |
| 17k | a unique index that covers only the rows matching typed conditions (`CreateUniqueIndex(..., new[] { "slug" }, IndexCondition.Null("archived_at"))`): a second live row with a slug is refused, an archived one with it is accepted, and the revert drops the index ([PartialIndexDemo.cs](PartialIndexDemo.cs)) |
| 17l | `RenameTable` keeps the rows and its revert renames back; `CreateSequence` steps from its start as `NextValueAsync` and `NextValuesAsync` draw, and is dropped by the revert ([RenameAndSequencesDemo.cs](RenameAndSequencesDemo.cs)) |
| 17m | `db.ExecuteAsync`, `ScalarAsync` and `RowsAsync` run a typed statement without SQL text: an update, a delete by predicate that a unit disposed without a commit takes back, a `Query<T>.CompilePurge()` statement that a commit keeps, and the refusal of a `RawSql` node ([TypedStatements.cs](TypedStatements.cs)) |
| 17n | table and column comments: `SetTableComment` and `SetColumnComment` set, replace and remove a comment on PostgreSQL and the schema catalog reads each state; SQLite stores none, so the call is refused by name before any statement and the catalog reads null ([ObjectComments.cs](ObjectComments.cs)) |
| 17o | `DropTrigger` and `DropFunction`: a trigger (and its function on PostgreSQL) made through the driver is dropped by name; an absent one is a no-op, and SQLite refuses `DropFunction` by capability ([StoredObjectsDemo.cs](StoredObjectsDemo.cs)) |
| 17p | foreign keys with referential actions and over two columns, written with typed arguments on `AddForeignKeyWithActions` and `AddCompositeForeignKey`: deleting a parent sets its children's key to NULL, a row that matches half of a two-column key is refused, and deleting one pair cascades over both columns of the key ([ForeignKeyActionsDemo.cs](ForeignKeyActionsDemo.cs)) |
| 17q | an index over one member of a JSON document (`IndexTerm.JsonKeyOf("doc", "theme")`): a read on that member finds its row and is planned against the index on both providers; the inverted index (`IndexMethod.Inverted`) is created as `jsonb_path_ops` on PostgreSQL and refused by name on SQLite ([JsonKeyIndexDemo.cs](JsonKeyIndexDemo.cs)) |
| 17r | a column of a table that holds rows is changed with `AlterColumn`: widened (`Int32` to `Int64`) with a default, the rows keep their values; a not-null rule over a NULL is refused by the database and changes nothing; `Int64` to `Int32` is refused by name before any statement ([AlterColumnDemo.cs](AlterColumnDemo.cs)) |
| 17s | a foreign key added with `AddForeignKeyWithActions(..., ifNotExists: true)` and dropped with `DropConstraint(table, name, ifExists: true)`: the same migration body applied again changes nothing, read back through `ISchemaCatalog.ConstraintAsync`; a drop without `ifExists` of an absent key is the database's error ([ConstraintGuardsDemo.cs](ConstraintGuardsDemo.cs)) |
| 17t | conditions and values written by column name, with no SQL text: `ColumnValue` and `ColumnPredicate` (a decimal, `Lower`, `In`, `&`, `\|`, `!`) pick the same rows on both providers as the filter of a `Select` and a `Delete`, a title that spells a `DROP TABLE` is only data, an `IndexCondition` converts to a predicate, and a unique index over live rows takes a predicate as its filter ([ColumnExpressionsDemo.cs](ColumnExpressionsDemo.cs)) |
| 17u | the admission queue: four flows queue behind the one held lease, a cancelled one leaves the queue alone, the others run one at a time in arrival order, and maintenance runs while the slot is held ([AdmissionQueueDemo.cs](AdmissionQueueDemo.cs)) |
| 17v | CHECK constraints as typed calls: `CreateTable` declares a named check on a column (`ColumnCheck`) and one at the table level (`Check`), `AddCheckConstraint` adds one to a table that holds rows (rebuilt on SQLite, native on PostgreSQL), a row that breaks a check is the database's refusal and a NULL condition is accepted, rows that already break the condition stop the add and change nothing, the guarded add applied again changes nothing, and `DropCheckConstraint` drops a check by name and refuses the name of a unique constraint ([CheckConstraintsDemo.cs](CheckConstraintsDemo.cs)) |
| 17w | `UpdateData` and `DeleteDataWhere(table, where)` in migrations: rows changed or removed by a `ColumnPredicate` with typed terms, a NULL condition leaves a row alone, a swap reads the row as it was, `Always()` touches every row on purpose, a forgotten filter and a library table are refused by name, and a hostile title is only data ([UpdateDataDemo.cs](UpdateDataDemo.cs)) |
| 17x | `InsertSelect` with a `SelectSource` in migrations: a table filled from other tables by name, a left join keeps a row with no match, `Distinct()` inserts duplicates once, `NewUuid()` gives every row its own id, a key that exists is skipped when the body is applied again, the typed statement reports the rows inserted, and a library table and a wrong count are refused by name ([InsertSelectDemo.cs](InsertSelectDemo.cs)) |
| 17y | unique constraints and composite keys as typed calls: `CreateTable` declares a composite `PrimaryKey` and a named multi-column `Unique`, `AddUniqueConstraint` adds one to a table that holds rows (rebuilt on SQLite, native on PostgreSQL), a repeated pair or tuple is the database's refusal, rows that already repeat the tuple stop the add and change nothing, and the guarded add applied again changes nothing ([UniqueConstraintsDemo.cs](UniqueConstraintsDemo.cs)) |
| 17z | `ReadTableAsync` and `StreamTableAsync` read every column of a table known only by its name, with no entity class: typed options, rows as `TableRow` over a `TableSchema` with the provider's CLR types (exact decimal, `Jsonb`, NULL as `null`), a unit that sees its own uncommitted row, and a library table, an absent table and an unknown column refused by name ([TableReadDemo.cs](TableReadDemo.cs)) |
| 17aa | custom fields: a `CustomFields` property is one hidden JSON column; a string, an int, a decimal that keeps its scale, a date, a list and a nested `JsonLiteValue` are set and read back typed, `SetCustomField` and `RemoveCustomField` change one key in one `UPDATE` and leave the others, and a read that does not fit and a bad field name are refused by name; a second line filters and orders by a field with `Db.CustomField<T>`, `CustomFieldHas` and `CustomFieldContains`, a field that is absent or of another kind reading as `NULL`; a third line indexes two of the fields in a migration with `IndexTerm.CustomFieldOf<T>`, plans the reads over the indexes and drops them by the revert ([CustomFieldsDemo.cs](CustomFieldsDemo.cs)) |
| 17ab | sharding: six customers land in the file their key selects (a plain SQLite driver counts the rows of each file), the same Guid in two files is two rows, a wrong routing key in the same bucket finds nothing, a second table reads the rows, a migration is applied to every file and repeated as a no-op, and a one-slot layout, an empty key and absent files are refused; PostgreSQL prints the refusal of the same open and the unchanged ordinary insert, read and delete; a host outside the admitted file-identity profile prints one refusal line ([ShardingDemo.cs](ShardingDemo.cs)) |
| 18 | the diagnostics sink (`SlowQueryReport.cs`) prints how many statements reached it and the slowest three |
| 19 | typed INNER and LEFT joins over two to four sources (`joins`, [Joins/JoinDemo.cs](Joins/JoinDemo.cs)) |
| 20 | save an explicit related graph (`graph-save`, [GraphSave/GraphSaveDemo.cs](GraphSave/GraphSaveDemo.cs)) |
| 21 | replace an owned collection (`orphans`, [Orphans/OrphanDemo.cs](Orphans/OrphanDemo.cs)) |
| 22 | pool and timeout options (`pool`, [PoolDemo.cs](PoolDemo.cs)) |
| 23 | the whole connection as one URL (`url`, [UrlDemo.cs](UrlDemo.cs)) |
| 24 | checkpoint, VACUUM, ANALYZE and REINDEX (`maintenance`, [MaintenanceDemo.cs](MaintenanceDemo.cs)) |
| 25 | transaction isolation and reads from a replica, PostgreSQL only; SQLite refuses the configuration (`connections`, [ConnectionDemo.cs](ConnectionDemo.cs)) |
| 26 | materialized views on PostgreSQL, refused by name on SQLite (`materialized-views`, [MaterializedViews/MaterializedViewDemo.cs](MaterializedViews/MaterializedViewDemo.cs)) |
| 27 | development schema sync (`schema-sync`, [SchemaSync/SchemaSyncDemo.cs](SchemaSync/SchemaSyncDemo.cs)) |
| 28a | an advisory session lease held by one context is refused to a second until released; SQLite refuses it by name (`locks`, [LockScopesDemo.cs](LockScopesDemo.cs)) |
| 28b | a named lock makes a second unit of work that asks for the same name wait for the first; on SQLite the one writer makes any second unit wait, whatever the name ([LockScopesDemo.cs](LockScopesDemo.cs)) |
| 28c | `ForNoKeyUpdate`: PostgreSQL still admits a referencing insert; on SQLite the one writer makes it wait ([LockScopesDemo.cs](LockScopesDemo.cs)) |
| 29a | `Db.AnyOf` passes a collection as one array parameter on PostgreSQL and one per value on SQLite (`predicates`, [PredicateOperatorsDemo.cs](PredicateOperatorsDemo.cs)) |
| 29b | `Db.NullSafeEquals` matches a missing value with a null and a key with its row ([PredicateOperatorsDemo.cs](PredicateOperatorsDemo.cs)) |
| 29c | `SetNowPlusMinutes` writes the server clock plus an interval ([PredicateOperatorsDemo.cs](PredicateOperatorsDemo.cs)) |
| 30a | an index term with `NullsFirst()`, read back from the catalog; SQLite refuses it by name (`index-options`, [IndexOptionsDemo.cs](IndexOptionsDemo.cs)) |
| 30b | an index term with `Collate(...)`, read back from the catalog ([IndexOptionsDemo.cs](IndexOptionsDemo.cs)) |
| 30c | an index over a JSON member read as a number on SQLite; PostgreSQL refuses it by name ([IndexOptionsDemo.cs](IndexOptionsDemo.cs)) |
| 30d | `CreateIndexConcurrently` lets an insert pass while it builds on PostgreSQL; SQLite refuses it by name ([IndexOptionsDemo.cs](IndexOptionsDemo.cs)) |
| 31a | `CheckIntegrityAsync` reads the whole database on SQLite; PostgreSQL refuses it by name (`maintenance-checks`, [MaintenanceChecksDemo.cs](MaintenanceChecksDemo.cs)) |
| 31b | while an exclusive scope is held, a read from a second context waits for it to end ([MaintenanceChecksDemo.cs](MaintenanceChecksDemo.cs)) |
| 32a | an enum column is stored by member name and an unknown stored name is refused by name (`value-mapping`, [ValueMappingDemo.cs](ValueMappingDemo.cs)) |
| 32b | `[CalculatedLower]` reads `lower(title)` and ignores an assigned value ([ValueMappingDemo.cs](ValueMappingDemo.cs)) |
| 32c | a 64-byte table name is refused by name on PostgreSQL and accepted on SQLite ([ValueMappingDemo.cs](ValueMappingDemo.cs)) |
| 33a | `UpsertAsync` inserts, updates with an increment and does nothing on a conflicting title (`write-features`, [WriteFeaturesDemo.cs](WriteFeaturesDemo.cs)) |
| 33b | `SoftTrashRead.ListAsync` lists the deleted draft of one tenant and nothing for another ([WriteFeaturesDemo.cs](WriteFeaturesDemo.cs)) |
| 34a | relations loaded eagerly by the model, suppressed for one read and loaded on demand in a scope (`relation-loading`, [RelationLoadingDemo.cs](RelationLoadingDemo.cs)) |
| 34b | a one-to-one pair loads from either side and a second dependent is refused ([RelationLoadingDemo.cs](RelationLoadingDemo.cs)) |
| 35 | `StreamProjectAsync` hands over the first row before the rest and releases the connection on an early stop (`streaming`, [StreamingDemo.cs](StreamingDemo.cs)) |
| 36 | a registered provider of your own, whose node visitor caps a `Take` of a real query (`provider-extension`, [ProviderExtensionDemo.cs](ProviderExtensionDemo.cs)) |
| 37 | `SchemaDiff.ObserveAsync` and `Compare` name the added column and the new table between a deployed schema and the model (`schema-diff`, [SchemaDiffDemo.cs](SchemaDiffDemo.cs)) |

The `Diagnostics` block of `appsettings.json` asks for every statement and flags those over 5 ms; chapter 18 shows what
the sink received.

### Run the query chapters with JIT or NativeAOT

The [query-sql entry](Program.cs) runs the [tree and named-read cases](Hierarchy.cs) and the
[row-lock wait case](RowLockWaitDemo.cs) using the same [account model](Ledger.cs) and assertions as the
full demo. It creates and removes a scratch database. For PostgreSQL, start the throwaway server with
`docker compose -f demo/compose.yaml up -d --wait` and set `ORMLITE_GRAPH_POSTGRES` to its
administrator connection string.

```sh
dotnet pack Neemle.OrmLite.slnx -c Release -o artifacts -m:1
dotnet run --project demo -c Release -p:DemoTfm=net10.0 -- query-sql sqlite
dotnet run --project demo -c Release -p:DemoTfm=net10.0 -- query-sql postgres
```

With the NativeAOT prerequisites installed, publish for the machine running the binary. For example, on Linux ARM64.

```sh
dotnet publish demo -c Release -p:DemoTfm=net10.0 -r linux-arm64 -p:PublishAot=true -o artifacts/query-sql-net10
./artifacts/query-sql-net10/OrmLiteDemo query-sql sqlite
./artifacts/query-sql-net10/OrmLiteDemo query-sql postgres
```

For .NET 11 use its SDK, `-p:DemoTfm=net11.0` and a separate native output directory. Both providers
finish with `query-sql chapter ok; scratch removed` after all checks pass and the scratch database is gone.

The run ends with `demo ok` only when every read-back value is what was written: the seeded row, the updated stars,
the query result, the delete, the trash count and the refused restore,
and when the temporary database folder is gone again.

The tracker chapters (8 to 16) and the migration history behind them are in `Tracker/`: `Migrations.cs` holds the
versions and `Chapters.cs` the chapters. Materialized views have their own case,
[`materialized-views`](#materialized-views); the library does not do a type change yet.
`WelcomeNote` inserts its row as an object with `InsertData<T>(NoteOrm.Descriptor, NoteOrm.Values, note)`; the tracker
seed does the same.

## Requested graphs (chapter 16a)

### Run this chapter with JIT or NativeAOT

Use the same project and [GraphChapter](Graph/GraphChapter.cs) checks directly after packing the current packages
as shown in [Run it](#run-it):

```sh
dotnet run --project demo/OrmLiteDemo.csproj -c Release -- graph sqlite
export ORMLITE_GRAPH_POSTGRES='Host=localhost;Username=postgres;Database=postgres'
dotnet run --project demo/OrmLiteDemo.csproj -c Release -- graph postgres
```

The graph route creates and removes its own scratch SQLite folder or uniquely named `graph_chapter_*` PostgreSQL
database. Use only a disposable PostgreSQL server where the account may create and drop databases. Credentials are
never printed. The default invocation without `graph` runs the full numbered demo.

With the NativeAOT prerequisites installed, publish the same project for the machine that will run the binary:

```sh
dotnet publish demo/OrmLiteDemo.csproj -c Release -r linux-arm64 -p:PublishAot=true -o artifacts/graph-native
artifacts/graph-native/OrmLiteDemo graph sqlite
artifacts/graph-native/OrmLiteDemo graph postgres
```

For .NET 11 use its SDK and `-p:DemoTfm=net11.0`, with a separate output directory. The chapter prints the actual
runtime, its existing membership/page/identity/overflow checks and `graph chapter ok; scratch removed` on success.
JIT and native executions use the same chapter, models and assertions described below.

[GraphAuthor](Graph/GraphAuthor.cs), [GraphBook](Graph/GraphBook.cs) and [GraphTag](Graph/GraphTag.cs) declare
collection, reference and many-to-many navigations. The [fixture](Graph/GraphFixture.cs) seeds four authors,
three books and two tags, then removes its rows and links when the chapter finishes.

[GraphChapter](Graph/GraphChapter.cs) compares an ordinary `ToListAsync()` with
`Page(db).ToGraphListAsync(Request(20))`. Both use the same `Where`, `OrderBy`, `Skip(1)` and `Take(2)`:
the page contains Alba and Bruno, and related rows do not multiply or consume its two roots.
The generated paths are `GraphAuthorOrm.Paths.Books`, `GraphAuthorOrm.Paths.Tags` and
`GraphAuthorOrm.Paths.Books.Then(GraphBookOrm.Paths.Editor)`.

The chapter checks each author's exact books and tags. Bruno is the same object as the requested Editor references,
and both authors share one tag instance. A nullable Editor stays null; the unrequested `GraphBook.Author` stays untouched.
The ordinary query leaves both navigation collections empty.

Every request supplies `GraphLimits(GraphTraversalLimits, GraphWorkLimits)` with six positive bounds:

| Group | Bound | Value in this fixture |
| --- | --- | --- |
| Traversal | `MaxDepth` | 2 |
| Traversal | `MaxPaths` | 3 |
| Traversal | `MaxNodes` | 3 |
| Work | `MaxRoots` | 2 |
| Work | `MaxRelatedRows` | 20 |
| Work | `MaxStatements` | 8 |

Choose all six for your application's fan-out and work. A second call uses `Request(1)` to lower only the
related-row bound. It catches `GraphLimitExceededException` for `GraphBudget.RelatedRows` and verifies that no list
was returned. A completed graph is returned only after every requested path succeeds.

Graph reads use sequential statements and add no implicit transaction, snapshot guarantee or automatic retry.
With `On(unitOfWork)` or `On(connection, transaction)`, the caller retains commit, rollback and disposal ownership.
See the [graph guide](../docs/relations.md#5-load-an-explicit-graph) for bound accounting, visibility and failure types.

## Generated foreign keys (chapter 16b)

The [parent](ForeignKeys/ForeignKeyParent.cs) and [child](ForeignKeys/ForeignKeyChild.cs) are managed tables.
The child's nullable `Guid? ParentId` backs its `Parent` navigation, declared with
`[Reference(nameof(ParentId))]` and `[ForeignKey(ConstraintName, ReferentialAction.SetNull)]`.
The explicit constraint name is `fk_demo_child_parent`: `demo_fk_children.parent_id` references
`demo_fk_parents.id`. The [chapter](ForeignKeys/ForeignKeyChapter.cs) reads the real catalog and checks the single
constraint's exact name, endpoints and delete action on both providers.

Generated repositories insert a valid parent and child, update the child's `ParentId` to null and restore it, and read
the values back. Orphan inserts and updates must be refused. The parent has no `[SoftDelete]` annotation, so
`ForeignKeyParentOrm.DeleteAsync(db, parent.Id)` deletes it physically; the child survives with `ParentId` null.
The chapter then deletes its child row. Database `SetNull` applies to a physical delete; a soft-delete update
does not trigger an `ON DELETE` action or introduce an ORM navigation-save policy.

**Check enforcement as well as the catalog.** On SQLite, the chapter reads `PRAGMA foreign_keys` and requires `1`,
then exercises the orphan refusals and physical `SetNull`. Catalog or DDL presence alone does not establish
enforcement. The factory enables foreign keys when the connection string omits the setting; an explicit
`Foreign Keys=False` remains disabled and unenforced. The chapter expects enforcement and does not override that
choice. PostgreSQL enforces the installed constraint independently of this SQLite setting.

**Use a fresh database.** The opt-in adds the constraint to the generated baseline. An already recorded baseline
is not replayed when an attribute is added: existing databases need a reviewed explicit migration and validation
of their existing rows. The tracker's manually owned foreign keys and migrations remain unchanged, and a
loader-only `[Reference]` declaration adds no database constraint. See the
[relation guide](../docs/relations.md#3-choose-how-to-create-foreign-keys) and
[upgrade guidance](../docs/migrations.md#foreign-keys-fresh-baseline-and-existing-databases).

## Checkpoint a scratch database

[The maintenance chapter](MaintenanceDemo.cs) is selected by [the ordinary demo entry point](Program.cs). It migrates
a scratch database, inserts a [note](Note.cs), and reads it through the generated repository before and after
`db.Maintenance.CheckpointAsync()`. SQLite reports `Completed`. PostgreSQL reports the typed refusal for
`Capability.Checkpoint`. Both runs check the same row values and remove the scratch database before reporting success.
See [the checkpoint API](../docs/maintenance.md#checkpoint).

From the repository root, after [packing the packages](#run-it):

```sh
dotnet run --project demo -- maintenance sqlite
docker compose -f demo/compose.yaml up -d --wait
ORMLITE_GRAPH_POSTGRES='Host=localhost;Port=55432;Username=postgres;Database=postgres' \
  dotnet run --project demo -- maintenance postgres
docker compose -f demo/compose.yaml down -v
```

PostgreSQL uses the connection in `ORMLITE_GRAPH_POSTGRES` to create and drop a uniquely named scratch database.

## VACUUM a scratch database

The [VACUUM case](MaintenanceDemo.cs) writes two [notes](Note.cs), deletes one through the generated repository,
and calls [`VacuumAsync`](../docs/maintenance.md#vacuum). Both providers must report `Completed`. The case checks
the retained row's values, confirms the deleted row stays absent and checks scratch cleanup.

From the repository root, after [packing the packages](#run-it), run the same case on either provider:

```sh
dotnet run --project demo -c Release -- maintenance sqlite vacuum
docker compose -f demo/compose.yaml up -d --wait
export ORMLITE_GRAPH_POSTGRES='Host=localhost;Port=55432;Username=postgres;Database=postgres'
dotnet run --project demo -c Release -- maintenance postgres vacuum
```

For NativeAOT on Linux ARM64, use the same project and arguments:

```sh
dotnet publish demo -c Release -p:DemoTfm=net10.0 -r linux-arm64 -p:PublishAot=true -o artifacts/vacuum-native-net10
artifacts/vacuum-native-net10/OrmLiteDemo maintenance sqlite vacuum
artifacts/vacuum-native-net10/OrmLiteDemo maintenance postgres vacuum
```

With the .NET 11 SDK, set `-p:DemoTfm=net11.0` and use a separate publish output directory. On PostgreSQL, use the
disposable server above with an account that can create and drop scratch databases. After the PostgreSQL runs,
stop it with `docker compose -f demo/compose.yaml down -v`.

## Run all three writing maintenance operations

The [write maintenance case](MaintenanceDemo.cs) runs [VACUUM](../docs/maintenance.md#vacuum),
[ANALYZE](../docs/maintenance.md#analyze) and [REINDEX](../docs/maintenance.md#reindex) on the same scratch database
through the public API. ANALYZE and REINDEX target the notes table. Both providers report completion for all three
operations, then the case checks that the retained note is intact, the deleted note is absent and the scratch database
is removed.

From the repository root, [pack the packages](#run-it) and use the [PostgreSQL setup above](#vacuum-a-scratch-database)
for the PostgreSQL command:

```sh
dotnet run --project demo -c Release -- maintenance sqlite writes
dotnet run --project demo -c Release -- maintenance postgres writes
```

For NativeAOT on Linux ARM64, publish the same demo project and run it with the same arguments:

```sh
dotnet publish demo -c Release -p:DemoTfm=net10.0 -r linux-arm64 -p:PublishAot=true -o artifacts/maintenance-native-net10
artifacts/maintenance-native-net10/OrmLiteDemo maintenance sqlite writes
artifacts/maintenance-native-net10/OrmLiteDemo maintenance postgres writes
```

With the .NET 11 SDK, pass `-p:DemoTfm=net11.0` to `dotnet run` or `dotnet publish`. Use a separate output directory
when publishing the .NET 11 binary.

## Save an explicit graph

The [GraphSave guide](GraphSave/README.md) runs the same public cases and models with JIT or NativeAOT on
SQLite and PostgreSQL, using .NET 10 or 11. Pack the current checkout as shown in [Run it](#run-it), then select it:

```sh
dotnet run --project demo/OrmLiteDemo.csproj -c Release -- graph-save sqlite
ORMLITE_GRAPH_POSTGRES='Host=localhost;Port=55432;Username=postgres;Database=postgres' \
  dotnet run --project demo/OrmLiteDemo.csproj -c Release -- graph-save postgres
```

[GraphSaveDemo](GraphSave/GraphSaveDemo.cs), selected by [Program.cs](Program.cs), creates a fresh scratch database
and runs these checks before removing it:

| Case | What it checks |
| --- | --- |
| [Default-off](GraphSave/GraphSaveDefaultCase.cs) | Populated navigations remain unwritten without an explicit rule. |
| [Insert](GraphSave/GraphSaveInsertCase.cs) | Reference, collection and one exact Guid-key link commit together; FK binding leaves input objects untouched. |
| [Repeat](GraphSave/GraphSaveRepeatCase.cs) | Explicit updates and Unchanged anchors preserve omitted siblings and links without duplicating the pair. |
| [Rollback](GraphSave/GraphSaveRollbackCase.cs) | Two successful writes precede a third-statement constraint conflict; rollback removes the new prefix and preserves the existing row. |
| [Refusal](GraphSave/GraphSaveRefusalCase.cs) | Wrong actions, missing anchors, enabled FK constraints, partial inputs and pre-cancellation have their expected outcomes. |

Exit zero and `graph-save chapter ok; scratch removed` require every case and scratch cleanup to succeed.
See the guide for [models and explicit intents](GraphSave/README.md#models-and-explicit-intents),
[NativeAOT/.NET 11 commands](GraphSave/README.md#run-with-jit-or-nativeaot) and
[outcome and ownership boundaries](GraphSave/README.md#outcome-and-ownership-boundaries).

## Replace an owned collection

[OrphanDemo](Orphans/OrphanDemo.cs), selected by [Program.cs](Program.cs), uses ordinary public APIs and a fresh
scratch database. The same [parent](Orphans/OrphanDemoParent.cs), [child](Orphans/OrphanDemoChild.cs),
[soft child](Orphans/OrphanDemoSoftChild.cs) and assertions are used for either provider and runtime mode.
Pack the current checkout as shown in [Run it](#run-it), then select this chapter:

```sh
dotnet run --project demo/OrmLiteDemo.csproj -c Release -p:DemoTfm=net10.0 -- orphans sqlite
ORMLITE_GRAPH_POSTGRES='Host=localhost;Port=55432;Username=postgres;Database=postgres' \
  dotnet run --project demo/OrmLiteDemo.csproj -c Release -p:DemoTfm=net10.0 -- orphans postgres
```

`OrphanCollections.Relation<TParent,TChild,TParentKey,TChildKey>(navigation)` resolves a generated, typed owner-FK
binding. `BeginAsync(context, relation, parentKey, options, ct)` opens and owns one transaction, observes the complete
ordinary LIVE membership and returns an `OrphanReplacement<TChild,TChildKey>`. Its immutable `Observation` identifies
the original keys; `ApplyAsync(request, ct)` consumes that scope once. Supply five positive finite `OrphanLimits`
and explicitly select `Nullify`, physical `Delete`, or declared `SoftDelete`; the default `Disabled` mode grants no
authority and performs no database work. Nullify requires a nullable owner FK, and protected soft rows cannot be
physically purged by this API.

`OrphanReplacementRequest` carries desired keys and an immutable `OrphanPresentWrites<T>` builder: explicitly
`Insert` new desired children or `Update` observed ones, or pass `None`. Omitted original keys alone become removal
candidates. Present writes and exact candidates commit together; input objects, keys, FKs and collections remain
unchanged. Merely omitting a navigation in an ordinary graph save does not request removal.

| Case | What it checks |
| --- | --- |
| [Disabled](Orphans/OrphanDemoDisabled.cs) | No authority or implicit removal; explicit dormant writes and repeated apply are refused. |
| [Replacement](Orphans/OrphanDemoReplacement.cs) | Exact nullify and physical delete, duplicate collapse, unrelated owners and authoritative empty observation. |
| [Present writes](Orphans/OrphanDemoPresent.cs) | Insert, update and candidate removal commit together without mutating inputs. |
| [Soft delete](Orphans/OrphanDemoSoft.cs) | LIVE hides the retained row and keeps its original owner. |
| [Refusals](Orphans/OrphanDemoRefusals.cs) | CallerJoined, unsupported mode/purge, unobserved membership and wrong owner are refused. |
| [Bounds](Orphans/OrphanDemoBounds.cs) | Observed, desired, candidate, write and cumulative statement bounds refuse atomically. |
| [Rollback](Orphans/OrphanDemoRollback.cs) | A later PK conflict rolls back a successful present-write prefix and preserves existing membership. |
| [Cancellation](Orphans/OrphanDemoCancellation.cs) | The caller token survives cancellation; abandoned scopes roll back and release their resources. |

Exit zero and `orphans chapter ok; scratch removed` require all assertions and cleanup to succeed. The API owns its
connection and transaction; `CallerJoined` is refused. Dispose scopes with `await using`. A rollback acknowledgement
means `RolledBack`; disposal alone does not prove rollback. A lost commit response means `Unknown`, while cleanup
failure after an acknowledged commit reports `Committed` with `CommittedResult`. Inspect `OrphanException.Error`
and `Outcome`; its message and `ToString()` are safe, while a privileged `InnerException` can contain provider data.
Do not blindly retry an unknown outcome.

Diagnostics redact orphan writes the way they redact graph-save statements: the statement event and the
`db.statement` Activity tag read `graph-save`, no parameter values are published even when `LogParameters` is on,
and a failed write reports a generic error instead of the provider exception.

Known limitation (PostgreSQL, a child table with a trigger): the guard cannot prove what a trigger on the child table
does, so a replacement over a child table that holds any trigger refuses with `UnverifiedEffects` and `RolledBack`;
nothing is written. A soft-delete child with no trigger passes, and needs no row history. The runnable case is
[Soft delete](Orphans/OrphanDemoSoft.cs) with its [parent](Orphans/OrphanDemoParent.cs) and
[soft child](Orphans/OrphanDemoSoftChild.cs) model, run by the `orphans postgres` command above.

For NativeAOT, publish the same source for the machine that will execute it:

```sh
dotnet publish demo/OrmLiteDemo.csproj -c Release -p:DemoTfm=net10.0 -r linux-arm64 \
  -p:PublishAot=true -o artifacts/orphans-native-net10
artifacts/orphans-native-net10/OrmLiteDemo orphans sqlite
ORMLITE_GRAPH_POSTGRES='Host=localhost;Port=55432;Username=postgres;Database=postgres' \
  artifacts/orphans-native-net10/OrmLiteDemo orphans postgres
```

For .NET 11 use its SDK, `-p:DemoTfm=net11.0` and a separate `artifacts/orphans-native-net11` output directory.
The same chapter, models and assertions have passed all eight Linux-arm64 combinations of JIT/NativeAOT,
PostgreSQL/SQLite and .NET 10/11. Every run required the public assertions and scratch cleanup to succeed.

## Materialized views

The `materialized-views` case runs the same code on both providers. [Program.cs](Program.cs) selects
[MaterializedViewDemo](MaterializedViews/MaterializedViewDemo.cs); the model is
the [Score table](MaterializedViews/MaterializedViewModel.cs) and the
[TopScore materialized view](MaterializedViews/TopScore.cs). On PostgreSQL it creates the materialized view in a migration,
reads `ada`, adds a score for `cy`, still reads `ada` (the stored rows are stale until refreshed), calls
`RefreshMaterializedViewAsync<TopScore>()` and reads `ada,cy`. On SQLite, which has no materialized views, creating
and refreshing are refused with `CapabilityNotSupportedException` (capability `MaterializedView`) and the case checks
that no view was created. It uses the [scratch helper](Graph/GraphDemoDatabase.cs) and `ORMLITE_GRAPH_POSTGRES`, as
the joins case below, and prints `materialized-views ok; scratch removed` on success.

```sh
dotnet run --project demo/OrmLiteDemo.csproj -c Release -- materialized-views sqlite
dotnet run --project demo/OrmLiteDemo.csproj -c Release -- materialized-views postgres
```

## Development schema sync

The `schema-sync preview|apply` case shows `DevelopmentSchemaSync`, a **development-only** command. [Program.cs](Program.cs)
selects [SchemaSyncDemo](SchemaSync/SchemaSyncDemo.cs); [SchemaSyncModel.cs](SchemaSync/SchemaSyncModel.cs) holds the
current model (the generated descriptors of `SyncItem`, which gained a nullable `Note`, and the new `SyncTag`) and the
older model the scratch database is deployed from, with one row. `preview` prints the two additive changes and checks
that nothing changed. `apply` applies them, reads the old row back (`title=kept note=null`), shows that a second apply
is `NoOp`, and that a model dropping `title` is refused with `DevelopmentSchemaSyncException` listing the change while
the row stays. See [Development schema sync](../docs/migrations.md#development-schema-sync) for what is applied and
what is refused.

```sh
dotnet run --project demo/OrmLiteDemo.csproj -c Release -- schema-sync preview sqlite
dotnet run --project demo/OrmLiteDemo.csproj -c Release -- schema-sync apply postgres
```

## Typed joined reads

The `joins` chapter runs ordinary typed INNER and LEFT reads over two to four source occurrences, including self
joins and a four-occurrence chain. [Program.cs](Program.cs) selects [JoinDemo](Joins/JoinDemo.cs), which runs the
[cases](Joins/JoinDemoCases.cs) against a fresh scratch database. It reuses the generated
[GraphAuthor](Graph/GraphAuthor.cs), [GraphBook](Graph/GraphBook.cs) and [GraphTag](Graph/GraphTag.cs) models;
the [join fixture](Joins/JoinDemoFixture.cs) seeds three authors and three books.

### Run the same cases with JIT or NativeAOT

From the repository root, first pack this checkout as described in [Run it](#run-it). The demo consumes those three
packages through the local feed in [nuget.config](../nuget.config), rather than project references or the published
release. Keep the checkout unchanged between packing and running: package versions are derived from Git.
Use the .NET 10 SDK/runtime for the .NET 10 examples, and the .NET 11 SDK/runtime for the .NET 11 examples.

SQLite needs no server. For PostgreSQL, start the disposable server from [compose.yaml](compose.yaml); its account
must be able to create and drop databases. The [scratch helper](Graph/GraphDemoDatabase.cs) uses
`ORMLITE_GRAPH_POSTGRES`, independently of the numbered demo's `OrmLite__*` configuration, and removes its uniquely
named database or SQLite folder after each invocation.

```sh
docker compose -f demo/compose.yaml up -d --wait
export ORMLITE_GRAPH_POSTGRES='Host=localhost;Port=55432;Username=postgres;Database=postgres'

ORMLITE_EXPECT_DOTNET=10 dotnet run --project demo/OrmLiteDemo.csproj -c Release -p:DemoTfm=net10.0 -- joins sqlite
ORMLITE_EXPECT_DOTNET=10 dotnet run --project demo/OrmLiteDemo.csproj -c Release -p:DemoTfm=net10.0 -- joins postgres
ORMLITE_EXPECT_DOTNET=11 dotnet run --project demo/OrmLiteDemo.csproj -c Release -p:DemoTfm=net11.0 -- joins sqlite
ORMLITE_EXPECT_DOTNET=11 dotnet run --project demo/OrmLiteDemo.csproj -c Release -p:DemoTfm=net11.0 -- joins postgres
```

With the platform's NativeAOT prerequisites installed, publish the same [project](OrmLiteDemo.csproj) for its
execution machine. These commands use `linux-arm64`; substitute the RID matching your machine and native toolchain.

```sh
dotnet publish demo/OrmLiteDemo.csproj -c Release -r linux-arm64 -p:DemoTfm=net10.0 -p:PublishAot=true -o artifacts/joins-native10
ORMLITE_EXPECT_DOTNET=10 artifacts/joins-native10/OrmLiteDemo joins sqlite
ORMLITE_EXPECT_DOTNET=10 artifacts/joins-native10/OrmLiteDemo joins postgres

dotnet publish demo/OrmLiteDemo.csproj -c Release -r linux-arm64 -p:DemoTfm=net11.0 -p:PublishAot=true -o artifacts/joins-native11
ORMLITE_EXPECT_DOTNET=11 artifacts/joins-native11/OrmLiteDemo joins sqlite
ORMLITE_EXPECT_DOTNET=11 artifacts/joins-native11/OrmLiteDemo joins postgres

docker compose -f demo/compose.yaml down -v
```

Each invocation prints the actual runtime/provider and nine case results. Exit zero and
`joins chapter ok; scratch removed` require all assertions and cleanup to succeed. The same cases, models and
assertions have run in all eight combinations on Linux ARM64: JIT/NativeAOT, .NET 10.0.15/11.0.0 and
SQLite 3.53.3/PostgreSQL 19.0. Publishing alone does not run them; other platform/version profiles need their own run.

### Read the projection

This is the LEFT query from [BasicAsync](Joins/JoinDemoCases.cs), with the same explicit limits and typed slots:

```csharp
var a = GraphAuthorOrm.Query(db).AsJoinSource("author");
var b = GraphBookOrm.Query(db).AsJoinSource("book");
var select = new JoinSelection();
var name = select.AddRequired(a.Column(x => x.Name), "authorName");
var title = select.Add(b.Column(x => x.Title), "bookTitle");
var editor = select.Add(b.Column(x => x.EditorId), "editorId");
var query = Joined.From(a, new JoinLimits(4, 8, 128, 32, 32))
    .LeftJoin(b, a.Column(x => x.Id).Equal(b.Column(x => x.AuthorId)))
    .OrderBy(a.Column(x => x.Name)).ThenBy(b.Column(x => x.Title));
var rows = await query.ToListAsync(select);
```

Use the demo's `OrmLiteDemo` models and the `Neemle.OrmLite` / `Neemle.OrmLite.Generated` namespaces.
`rows[0].Get(editor)` is a typed cell: inspect `SourcePresent` and `IsNull` before reading `Value`.
A matched book with a NULL editor is present and null; Cedar's missing book is absent and null.
`Value` throws `MissingValue` for either null or absence, including nullable CLR types. `AddRequired` refuses a
potentially absent LEFT-side result with `RequiredNullable`; it does not infer non-nullability from a later WHERE.
Slots belong to the selection captured at execution; an unrelated or subsequently added slot produces `WrongSlot`.

### What the nine cases check

All cases are in [JoinDemoCases.cs](Joins/JoinDemoCases.cs); [JoinDemoChecks](Joins/JoinDemoChecks.cs) contains the
assertion and safe result-reporting helpers.

| Printed case | Expected behavior |
| --- | --- |
| `left-presence` | Four rows, including unmatched Cedar; matched NULL editor differs from absent book. |
| `inner-multiplicity` | Three matching book rows; Aster appears twice, without deduplication. |
| `right-on-and-outer-where` | A captured right filter preserves unmatched LEFT rows; explicit result WHERE removes them. |
| `captured-parameters-and-joined-page` | Bound hostile-looking text, frozen source query and a two-row joined page; later selection mutation cannot change the result. |
| `four-occurrences-previous-edge-chain` | A mixed four-occurrence chain references previous edges and returns five exact rows. |
| `self-join` | Two distinct tokens for the same model return three exact pairs. |
| `borrowed-root-unbound-right` | One read uses the root's supplied connection/transaction; both remain caller-owned. |
| `required-limit-overflow-and-take-zero` | Required nullable projection and oversized Take refuse; Take(0) sends no command; overflow returns no partial list. |
| `pre-canceled` | The caller's canceled token is preserved and no command is attempted. |

### Semantics and limits

Each `AsJoinSource` captures an independent occurrence and its supported query state; later query edits do not alter
it. Give every occurrence a distinct ASCII identifier alias, including repeated types. Column tokens bind to that
exact occurrence. Typed constants are bound parameters, and predicates use SQL three-valued NULL semantics.
The root's captured filters remain in WHERE; each right source's captured filters/live scope belong to its own ON.
An explicit `JoinQuery.Where` filters the joined result, so a right-side comparison can remove unmatched LEFT rows.

Supported joins execute one SQL read, preserving one-to-many multiplicity. Order and Skip/Take apply to joined rows
after filtering, with no root deduplication, navigation assembly or client-side join. Supply a total order for stable
paging; this fixture's author-name/book-title pairs are unique. Paging without any order refuses, and ties in a
non-total order remain unspecified. Joins do not save entities or populate navigations.

`JoinLimits` supplies five positive finite bounds: sources (at most four), selected columns, predicate nodes,
parameters and materialized rows. The example values are fixture budgets, not production defaults. Provider parameter
capacity also applies. Whatever the predicate-node bound, a predicate (an ON, a result WHERE or a captured source
filter) nests at most 128 levels deep, and an ON counts one more level for each captured filter of its right source,
which is ANDed onto it; a deeper one is refused with `LimitExceeded` before any SQL is built. Take above the row bound refuses; overflow throws without returning a successful prefix.
These bounds do not bound database join cardinality, execution-plan cost or latency.

The supported source is an ordinary registered table with one nonnullable scalar primary key and generated scalar
bindings. Physical Guid/string/bool/int/long/UTC DateTime columns and mapped nullable forms are admitted; ordering
excludes Guid and bool. Declared calculated Lower text is projection-only. Views, composite/keyless sources,
arbitrary LINQ/calculations, nonroot paging and RIGHT/FULL/CROSS/grouped/write joins are outside this surface.
Any source mask or conditional mask refuses `UnsupportedVisibility` before I/O, even on an unselected field;
do not remove a policy to make a join succeed. Joining grants no new source authorization.

An unbound root owns its opened connection, command and reader; a bound root retains the caller's exact connection
and transaction, with no automatic commit, rollback, replacement or retry. Cancellation/provider/mapping failure
discards the result list and cleans up owned resources. Original errors remain sensitive programmatic diagnostics;
do not automatically log their inner exceptions. The public chapter checks pre-cancellation and ordinary ownership,
not injected native transport or cleanup failures.

## Typed JSON columns

`Board.Layout` is a record and `Board.Watchers` a list, each marked `[JsonColumn]`: the column is `jsonb` on PostgreSQL and
JSON text on SQLite, and the generated code reads and writes it through Neemle.JsonLite, the library's built-in codec.
There is nothing to bind: the demo project sets no JSON build property, because the Neemle.OrmLite package brings
Neemle.JsonLite and makes `[JsonColumn]` one of its root attributes, so json.lite generates the codec of every
`[JsonColumn]` property type at build time, without reflection.
The chapter inserts a board, reads it back typed, replaces the layout with `Query().Set(...)` and finds it
again with `Db.JsonKeyEquals` on a key inside the typed column. See
[JSON columns as typed properties](../docs/entities.md#json-columns-as-typed-properties).

## Custom fields (chapter 17aa)

`DemoCustomer.Fields` is a `CustomFields` property: the application defines the fields, the ORM keeps them in one hidden
`NOT NULL` JSON object column (`jsonb` on PostgreSQL, JSON text on SQLite) that the generated baseline creates with the table,
and the code only sets and gets named, typed values. It handles no JSON text and no codec; the demo project sets no JSON
build property, and the nested `plan` field is a `JsonLiteValue`, the Neemle.JsonLite value the library is built on. The
chapter inserts a customer with six fields, reads them back typed (the `decimal` keeps its scale, the list its order), then
changes one key per statement with `Query().SetCustomField` and `RemoveCustomField` (the key another writer committed
meanwhile stays, which a whole-entity update would have overwritten), and shows the two refusals: a read that does not fit
is a `CustomFieldException` naming the type and the stored kind, and a field name outside `[A-Za-z_][A-Za-z0-9_]{0,62}`
is an `ArgumentException`. The second line of the chapter adds three customers of one batch and queries them with
`Db.CustomField<T>` (`seats >= 10` by seats descending, the tier `gold`, no tier, the order by a renewal date with the
customer that has none last), `Db.CustomFieldHas` and `Db.CustomFieldContains` (a tag, and its negation); the customer whose
`seats` is the string `"n/a"` reads as `NULL` for a number, so it matches no comparison. The query code names no JSON text, key
path or provider SQL, and the same rows come back, in the same order, on SQLite and on PostgreSQL. The third line (ORML-312) runs a
migration that indexes the tier and the seats with `IndexTerm.CustomFieldOf<string>(DemoCustomerOrm.Descriptor, "Tier")` and
`CustomFieldOf<int>(..., "seats")`: the migration names the entity, the field and its type and never the hidden column's JSON
expression, the two reads above are planned over the new indexes (SQLite `EXPLAIN QUERY PLAN`; PostgreSQL a plan with sequential
scans switched off for one transaction), they find the same rows, and the revert drops both indexes (the derived inverse).
See [Index a custom field](../docs/migrations.md#index-a-custom-field),
[Custom fields](../docs/entities.md#custom-fields), [Change one custom field in one
statement](../docs/queries.md#change-one-custom-field-in-one-statement) and [Filter and order on a custom
field](../docs/queries.md#filter-and-order-on-a-custom-field).

## Sharding (chapter 17ab)

`ShardOrder` (`ShardOrder.cs`) is mapped to one logical table, `shard_orders`, whose rows live in two SQLite files.
`ShardingDemo.cs` is the case: it declares the layout, binds the generated descriptor to the routing key (`Customer`) and the
`Guid` key (`Id`), migrates (every file is created, stamped and given version `v1`), inserts six customers and lets a plain
SQLite driver count the rows in a copy of each file (3 and 3), shows that the same `Guid` in two files is two rows and
that a wrong routing key in the same bucket finds, changes and removes nothing, reopens the files with a second table, repeats the migration
(`AlreadyCurrent` in both) and applies an additive version, and ends with the refusals (a one-slot layout, an empty key,
files that do not exist). It runs as part of the whole demo and on its own:

    dotnet run --project demo -c Release -- shard sqlite        # prints "shard chapter ok"
    ORMLITE_GRAPH_POSTGRES='Host=127.0.0.1;Port=55432;Username=postgres' dotnet run --project demo -c Release -- shard postgres

The SQLite files are admitted only on a Linux host with a local `ext4` directory (see
[the admitted profile](../docs/sharding.md#the-admitted-profile)). The chapter uses a temporary folder, or the directory
named by `ORMLITE_DEMO_SHARD_DIR`; in a container, mount an ext4 volume there (a container's overlay file system is
refused):

    docker run --rm -v "$PWD":/src -v shard-scratch:/scratch -e ORMLITE_DEMO_SHARD_DIR=/scratch \
      mcr.microsoft.com/dotnet/sdk:10.0 sh -c 'cd /src && dotnet run --project demo -c Release -- shard sqlite'

On any other host the same call is refused with `UnsupportedProfile`, no file is created, and the chapter prints one line
saying so and passes. On PostgreSQL the same `OpenShardedAsync` is refused with `UnsupportedProvider` before a connection
opens, and the ordinary unsharded insert, read and delete are shown unchanged. The folder is removed at the end of every run.
See [Shard one table across SQLite files](../docs/sharding.md).

<a id="soft-delete-restore-and-history"></a>
## Soft delete and the refused restore

`Draft` (`Trash.cs`) is a `[SoftDelete]` entity: deleting it moves the row to the trash, and `IncludingDeleted()` still
sees it. The library keeps no row history in this release, so the entity's mode is `Off` (the demo sets the
`OrmLiteRowHistory` build property to `Off` in `Directory.Build.props`), and `RestoreAsync` is refused by name: it throws
`RowHistoryModeException` before any SQL is sent, and the chapter checks that the draft is still in the trash. The chapter
runs on either provider and prints the same lines. See [Soft delete and row history](../docs/row-history.md).

## Defaults you did not have to set

- the soft-delete tenant column is `TenantId` (override with the `OrmLiteDefaultTenant` build property, or per
  entity with `[SoftDelete(Tenant = "OwnerId")]`; `SoftDeleteAttribute.Platform` means no tenant at all)
- the soft-delete column is `DeletedAt` (`[SoftDelete("RemovedAt")]` names another property)
- the row history mode of a `[SoftDelete]` entity is `Off` (say so with `History = RowHistoryMode.Off` on the attribute
  or the `OrmLiteRowHistory` build property; an entity that says neither gets the warning `ORMLITE067`)
- table and column names are the snake_case of the class and property names
- the SQLite database is created if it does not exist, with foreign keys enabled unless explicitly disabled in the
  connection string, and a 30 second busy timeout

## Things that are worth knowing before you copy this

**The SQLite file in the demo is disposable.** When the block names SQLite and no `Path` or `ConnectionString`,
`ScratchDatabase.cs` creates a temporary folder, points `Path` at a file in it, and removes the folder when the demo
ends. Name a `Path` and the file is yours and stays.

**`[Index]` takes property or column names; a term can carry a direction.** `[Index("tenant_id", "title desc", Unique = true,
LiveOnly = true)]` names a column and a property with a sort direction, while `Tenant = "OwnerId"` and `[SoftDelete("RemovedAt")]` name C#
properties. An `[Index]` on a property indexes that field. `LiveOnly` makes a unique index that only counts rows that
are not in the trash (`ORMLITE004` when it is not unique or the entity is not `[SoftDelete]`).

**An explicit `[Migration]` runs between the generated ones.** `db.MigrateAsync()` collects every migration,
generated and explicit, and applies the ones not yet recorded in `schema_migrations` in ordinal order of their
version string, one transaction each. The generated baseline is `0000_...` and the generated index migration
`0001_...`; the reconciliations that finish a run start with `9900_`, so `0100_welcome_note` runs after the tables
exist and before the reconciliations. Every `[Migration]` names `Reversibility.Reversible` or `Reversibility.Irreversible`
(`ORMLITE006` otherwise).

**The baseline is applied once.** A table for an entity added after a database has run the baseline is not created by
running again; write a `[Migration]` that creates it.

**`db.MigrateAsync()` finds the migrations by itself.** The build registers each assembly's generated migrations
when the assembly starts, so there is no class to name. To migrate an explicit list (a test, or an assembly the program
has not touched yet), pass it: `db.MigrateAsync(<YourAssemblyName>Migrations.Contributions)`, the generated class
in the `Neemle.OrmLite.Generated` namespace (letters and digits of the assembly name only).

**`[SoftDelete]` keeps no history in this release.** Deleting marks the row and hides it from queries; restoring it is
refused by name, and nothing records who changed a row.

**The demo restores into `artifacts/.demo-packages`.** `Directory.Build.targets` compares the packed files with the
ones it restored last time and, when they differ, removes its restored copy of the three packages first, so packing the
same version again and running the demo uses the new build.
