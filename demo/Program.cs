// What this file shows
//   The whole demo, top to bottom: load settings, open a database, create or upgrade its schema, use it, and check
//   what came back. Each numbered line it prints is one "chapter"; the program ends with the line "demo ok" and exit code
//   0 only if every check passed, otherwise "demo FAILED" and exit code 1. Nothing here names a database: the same
//   code runs on SQLite (the default, no setup) and on PostgreSQL (change the "OrmLite" settings; see README.md).
//
// Library features exercised in this file
//   OrmLiteOptions.Load(): reads the "OrmLite" block of appsettings.json, then lets OrmLite__* environment variables
//       override it setting by setting.
//   OrmLite.OpenAsync(options): picks the provider the settings name (the package must be referenced: this demo
//       references both) and returns an OrmContext, here called db.
//   db.MigrateAsync(): applies every migration not yet recorded in the schema_migrations table, in version order: the
//       ones the source generator wrote from the [Table] classes and the hand-written [Migration] classes.
//   The generated repositories (NoteOrm and the others, namespace Neemle.OrmLite.Generated): typed Insert, Update,
//       Get, Delete and Query, written at build time from the entity classes. No SQL is written anywhere in the demo.
//   Query<T>: lambdas (n => n.Title == title) are turned into a tree of nodes and then into SQL by the provider.
//   Diagnostics sink: see SlowQueryReport.cs.
//
// How to read the output (the chapters, in the order they run; the numbers are the ones in the printed lines)
//   1       Program.cs   connect and migrate. Prints the provider id, 'sqlite' or 'postgres'.
//   2       Program.cs   an explicit migration (Note.cs, WelcomeNote) seeded a row; prints its title 'welcome'.
//   3       Program.cs   insert, update, read back and a lambda query: prints "1 note(s) with 3 or more stars".
//   4       Program.cs   delete: prints "0 note(s) left".
//   5-6     Trash.cs     soft delete (0 live, 1 with trash), and the restore refused by name because the entity keeps
//                        no row history (RowHistoryModeException).
//   8       Tracker/     the tracker schema built by nine migrations, read back from the database catalog: which
//                        columns exist, that old rows kept their data and got column defaults.
//   9       Tracker/     a unit of work: one commit, one refused change that rolls back, one failure partway that rolls back.
//   10      Tracker/     indexes: how each provider writes a descending composite index (the same text on both here),
//                        the indexes declared on Note, and a unique index refusing a duplicate.
//   11      Tracker/     several aggregates (count, sum, min, distinct count, filtered counts) in one statement.
//   12      Tracker/     one statement with three nested EXISTS across four tables.
//   13      Tracker/     JSON: filters, ordering and in-place changes on a JSON document column.
//   14      Tracker/     views: create (in a migration), read, replace, and a refused write.
//   15      Tracker/     deleting a team removes its projects, items and comments through three cascading foreign keys.
//   16      Tracker/     grouped reports: GROUP BY with HAVING and ordering by an aggregate.
//   16a     Graph/       an explicit graph over two paged authors, loaded within stated bounds.
//   16b     ForeignKeys/ a generated foreign key: the catalog, orphan refusals and SetNull on a parent delete.
//   17      Ledger.cs    money with exact decimals: transfers between two accounts in a unit of work.
//   17a-17d EntityWrites.cs  a composite key, a key the database generates, a row version that refuses a stale save,
//                        and lifecycle hooks around the generated insert, update and delete.
//   17e     JsonColumns.cs  a JSON column read and written as a typed property through the built-in Neemle.JsonLite codec.
//   17f     Hierarchy.cs a tree in one parent column: everything below a row and the path above it, one recursive
//                        statement each, and a named read (WITH ... AS) filtered like a table.
//   17h     Mapping/     embedded value objects, a single-table family and an external mapping of an attribute-free
//                        class (Mapping/MappingChapter.cs, models in Mapping/MappingModels.cs).
//   17j     MigrationTimeoutDemo.cs  limits a migration declares on its builder: one that fits is applied, one that waits
//                        past its lock timeout for a row another transaction holds fails, is rolled back and is not recorded.
//   17p     ForeignKeyActionsDemo.cs  foreign keys with a referential action and over two columns, written with typed
//                        arguments: deleting a parent sets its children's key to NULL, a row that matches half of a
//                        two-column key is refused, and deleting a pair deletes its lines over both columns.
//   17i     ConstraintViolations.cs  a unique, a foreign key, a check and a not-null constraint refuse a write and each is
//                        caught as one ConstraintViolationException; it prints the constraint name the provider reports
//                        for the duplicate key (none on SQLite, which reports the kind only).
//   17k     PartialIndexDemo.cs  a unique index that covers only the rows matching typed conditions: a second live row
//                        with a slug is refused, an archived one with it is accepted, and the revert drops the index.
//   17l     RenameAndSequencesDemo.cs  a table renamed by a migration keeps its rows and is renamed back by the revert;
//                        a sequence created on PostgreSQL steps from its start and is dropped by the revert, and SQLite,
//                        which has none, refuses the migration by name.
//   17m     TypedStatements.cs  a typed statement run on a context and inside a unit of work: an update, a delete by
//                        predicate that a disposed unit takes back and a compiled purge that a commit keeps, and the
//                        refusal of a RawSql node. No SQL is written; the printed counts are the same on both providers.
//   17n     ObjectComments.cs  a table and a column carry a comment: PostgreSQL sets, replaces and removes it and the schema
//                        catalog reads each state back; SQLite stores none, so the call is refused by name before any statement and
//                        the catalog reads null.
//   17o     StoredObjectsDemo.cs  a trigger (and on PostgreSQL its function) made through the driver is dropped by name with
//                        DropTrigger and DropFunction; an absent one is a no-op and SQLite refuses DropFunction by capability.
//   17q     JsonKeyIndexDemo.cs  an index over one member of a JSON document, planned against by a read on that member; an
//                        inverted (GIN) index for containment on PostgreSQL, and its refusal by name on SQLite.
//   17r     AlterColumnDemo.cs  a column of a table that holds rows is widened and given a default; the rows keep their
//                        values, a not-null rule over a NULL is refused and changes nothing, and a conversion the two
//                        providers would not store alike is refused by name before any statement.
//   17s     ConstraintGuardsDemo.cs  a foreign key added with ifNotExists and dropped with ifExists: the same migration
//                        body applied again changes nothing, the library's own catalogue decides it, and a drop of an
//                        absent key without ifExists is the database's error.
//   17t     ColumnExpressionsDemo.cs  conditions and values written by column name with typed builders (ColumnValue and
//                        ColumnPredicate): a decimal, lower(), a list of values, AND, OR and NOT decide the same rows on both
//                        providers, a hostile title is data, an IndexCondition converts, and a unique index over live rows
//                        takes the predicate as its filter.
//   17u     AdmissionQueueDemo.cs  four flows queue behind the one held lease (SQLite's default, or
//                        OrmLite:Admission:Request:MaxActive=1 on PostgreSQL), one is cancelled and leaves the queue, the others run
//                        one at a time in arrival order, and maintenance runs while the slot is held.
//   17v     CheckConstraintsDemo.cs  CHECK constraints as typed calls: CreateTable declares a named check on a column and one at the
//                        table level, AddCheckConstraint adds one to a table that holds rows (rebuilt on SQLite, native on
//                        PostgreSQL), a row that breaks a check is the database's refusal and a NULL condition is accepted, rows that
//                        already break the condition stop the add and change nothing, the guarded add applied again changes nothing,
//                        and DropCheckConstraint drops a check by name and refuses the name of a unique constraint.
//   17w     UpdateDataDemo.cs  rows changed or removed by a condition in a migration, with no SQL text: UpdateData sets
//                        columns from typed terms and DeleteDataWhere(table, where) removes rows, each one statement of
//                        the unit; the condition is required (Always() touches every row on purpose), a NULL condition
//                        leaves a row alone, a swap reads the row as it was, a library table is refused by name and a
//                        hostile title is only data.
//   17x     InsertSelectDemo.cs  a table filled from other tables in a migration, with no SQL text and no entity class:
//                        InsertSelect takes a SelectSource (one aliased table, inner and left joins, typed terms, a filter,
//                        DISTINCT); a left join keeps a row with no match, DISTINCT inserts duplicates once, NewUuid gives every
//                        row its own id, a key that exists is skipped when the body is applied again, and a library table is
//                        refused by name.
//   17y     UniqueConstraintsDemo.cs  a composite PrimaryKey and a named Unique constraint declared in CreateTable, and
//                        AddUniqueConstraint on a table that holds rows (rebuilt on SQLite, native on PostgreSQL): a repeated pair or
//                        tuple is refused, rows that already repeat the tuple stop the add and change nothing, and the guarded
//                        add applied again changes nothing.
//   17z     TableReadDemo.cs  every column of a table known only by its name at run time, with no entity class and no SQL text:
//                        ReadTableAsync takes the name and typed options (a ColumnPredicate, an order by column names, a Limit) and
//                        returns the rows as TableRow over a TableSchema, each value of the provider's documented CLR type (an exact
//                        decimal, a Jsonb document, NULL as null); StreamTableAsync is the same read one row at a time, a unit of
//                        work sees its own uncommitted row, and the library's own table, an absent table and an unknown column are
//                        refused by name before the data statement runs.
//   17aa    CustomFieldsDemo.cs  an entity with a CustomFields property keeps application-defined fields in one hidden JSON
//                        column: typed values (a string, an int, a decimal that keeps its scale, a date, a list, a nested
//                        JSON value) are set and read back, SetCustomField and RemoveCustomField change one key in one
//                        UPDATE and leave the others, a read that does not fit and a bad field name are refused by name; a second
//                        line filters and orders customers by a field with Db.CustomField<T>, CustomFieldHas and CustomFieldContains,
//                        a field that is absent or of another kind reading as NULL.
//   17ab    ShardingDemo.cs  rows of one table spread over several SQLite files (ShardedTable): six customers land in the
//                        files their key selects, the same Guid in two files is two rows, a wrong key in the same bucket finds
//                        nothing, a second table reads the rows, a migration is applied to every file and repeated as a no-op,
//                        and a one-slot layout, an empty key and absent files are refused. A host outside the admitted
//                        file-identity profile prints one refusal line instead; PostgreSQL prints the refusal of the same
//                        open (UnsupportedProvider) and the unchanged ordinary insert, read and delete.
//   18      SlowQueryReport.cs  how many statements the library ran and the three slowest. The count and the times
//                        change on every run and differ between providers, so they are not compared.
//   Then "demo ok". Apart from the provider id in 1, the user id in 7, the constraint name in 17i, the sequence outcome
//   in 17l, the outcome words of 17n and 17q (stored or created on PostgreSQL, refused on SQLite) and the counts and times in 18, the printed
//   lines are the same on SQLite and on PostgreSQL. Chapters 8 to 16 live in
//   Tracker/Chapters.cs; their schema is Tracker/Migrations.cs and Tracker/Entities.cs, and the views are
//   Tracker/Views.cs. demo/README.md says which file shows which chapter.

using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using OrmLiteDemo;

if (args.FirstOrDefault() == "joins") return await JoinDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "graph") return await GraphDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "orphans") return await OrphanDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "graph-save") return await GraphSaveDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "query-sql") return await RowLockWaitDemo.RunChapterAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "pool") return await PoolDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "url") return await UrlDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "maintenance") return await MaintenanceDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "connections") return await ConnectionDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "materialized-views") return await MaterializedViewDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "schema-sync") return await SchemaSyncDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "shard") return await ShardingChapter.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "locks") return await LockScopesDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "predicates") return await PredicateOperatorsDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "index-options") return await IndexOptionsDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "maintenance-checks") return await MaintenanceChecksDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "value-mapping") return await ValueMappingDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "write-features") return await WriteFeaturesDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "relation-loading") return await RelationLoadingDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "streaming") return await StreamingDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "provider-extension") return await ProviderExtensionDemo.RunAsync(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "schema-diff") return await SchemaDiffDemo.RunAsync(args.Skip(1).ToArray());

// The settings: provider and credentials come from appsettings.json (next to the program) and OrmLite__* environment
// variables, never from code.
var options = OrmLiteOptions.Load();
// The diagnostics sink is an object, so it is attached in code. appsettings.json asks for every statement to be reported
// (see README.md), and reporting without a sink is a start-up error, so this has to happen before OpenAsync.
var report = new SlowQueryReport();
options.Diagnostics.Sink = report;
// SQLite lets one connection into a database at a time by default (the admission queue, chapter 17u). Several chapters
// below hold a connection or a unit of work and ask the same context for another one (a catalog read beside repository
// reads, a lock holder beside a migration), which would wait for the first for ever, so this context states a larger
// limit. Chapter 17u shows the default on a second context over the same file.
if (string.Equals(options.Provider, "sqlite", StringComparison.OrdinalIgnoreCase))
{
    options.Admission.Request.MaxActive ??= 8;
    options.Admission.Background.MaxActive ??= 8;
}

// On SQLite with no file configured, make a temporary database file (removed at the end). Does nothing otherwise.
using var scratch = ScratchDatabase.IfNoneConfigured(options);
bool ok;
string provider;
// Open the database. `await using` closes the library's connections when the block ends.
await using (var db = await OrmLite.OpenAsync(options))
{
    provider = db.Provider.Id;
    // Create or upgrade the schema: runs the generated baseline (the tables of the [Table] classes that are Managed),
    // the generated indexes, then every [Migration] (0100_..., 0200_... to 0280_...) in version order, then the generated
    // reconciliations. A migration that is already recorded is skipped, so this is safe to run again.
    await db.MigrateAsync();
    Console.WriteLine($"1. connected to '{db.Provider.Id}' and applied the migrations");

    // The row that WelcomeNote (Note.cs) inserted while migrating. GetAsync returns null if there is no such key.
    var welcome = await NoteOrm.GetAsync(db, Guid.Parse(WelcomeNote.Id));
    Console.WriteLine($"2. the explicit migration seeded '{welcome?.Title}'");

    // The title carries a fresh GUID because the notes table has a unique index on title (Note.cs): a second run against a
    // database that kept its rows must not insert the same title twice.
    var title = "first " + Guid.NewGuid().ToString("N");
    var note = new Note { Id = Guid.NewGuid(), Title = title, Body = "hello", Stars = 1 };
    // Insert, change a property and write the whole row back, then read it by key.
    await NoteOrm.InsertAsync(db, note);
    note.Stars = 5;
    await NoteOrm.UpdateAsync(db, note);
    var saved = await NoteOrm.GetAsync(db, note.Id);
    // A query written as a lambda; the library turns the condition into SQL and runs it in the database, not over
    // objects in memory.
    var liked = await NoteOrm.Query(db).Where(n => n.Title == title && n.Stars >= 3).OrderBy(n => n.Title).ToListAsync();
    Console.WriteLine($"3. inserted, updated and queried with a lambda: {liked.Count} note(s) with 3 or more stars");

    // Delete by key, then count what is left with that title (a database-side COUNT).
    await NoteOrm.DeleteAsync(db, note.Id);
    var remaining = await NoteOrm.Query(db).Where(n => n.Title == title).CountAsync();
    Console.WriteLine($"4. deleted: {remaining} note(s) left");

    // The other chapters, in the order of the output. Each prints its own lines and returns true when everything it read
    // back was what it expected.
    var trash = await TrashChapter.RunAsync(db);
    var tracker = await TrackerChapters.RunAsync(db);
    var ledger = await LedgerChapter.RunAsync(db);
    var writes = await EntityWritesChapter.RunAsync(db);
    var json = await JsonColumnChapter.RunAsync(db);
    var hierarchy = await HierarchyChapter.RunAsync(db);
    var rowLockWait = await RowLockWaitDemo.RunAsync(db);
    var mapping = await MappingChapter.RunAsync(db);
    var migrationLimits = await MigrationTimeoutDemo.RunAsync(db);
    var partialIndex = await PartialIndexDemo.RunAsync(db);
    var renameAndSequences = await RenameAndSequencesDemo.RunAsync(db);
    var foreignKeyActions = await ForeignKeyActionsDemo.RunAsync(db);
    var jsonKeyIndex = await JsonKeyIndexDemo.RunAsync(db);
    var alterColumn = await AlterColumnDemo.RunAsync(db);
    var constraintGuards = await ConstraintGuardsDemo.RunAsync(db);
    var columnExpressions = await ColumnExpressionsDemo.RunAsync(db);
    var admission = await AdmissionQueueDemo.RunAsync(db, options);
    var checkConstraints = await CheckConstraintsDemo.RunAsync(db);
    var updateData = await UpdateDataDemo.RunAsync(db);
    var insertSelect = await InsertSelectDemo.RunAsync(db);
    var uniqueConstraints = await UniqueConstraintsDemo.RunAsync(db);
    var tableRead = await TableReadDemo.RunAsync(db);
    var customFields = await CustomFieldsChapter.RunAsync(db);
    var sharding = await ShardingChapter.RunAsync(db);
    var isolation = await ConnectionDemo.CheckIsolationAsync(db);
    var constraints = await ConstraintViolationChapter.RunAsync(db);
    var typedStatements = await TypedStatementChapter.RunAsync(db);
    var comments = await ObjectComments.RunAsync(db);
    var storedObjects = await StoredObjectsDemo.RunAsync(db);
    var reported = report.Print(top: 3);

    // "demo ok" requires every value read back to be what was written, and every chapter to have passed.
    ok = welcome?.Title == "welcome"
        && saved?.Stars == 5
        && liked.Count == 1 && liked[0].Id == note.Id
        && remaining == 0
        && trash
        && tracker
        && ledger
        && writes
        && json
        && hierarchy
        && rowLockWait
        && mapping
        && migrationLimits
        && partialIndex
        && renameAndSequences
        && foreignKeyActions
        && jsonKeyIndex
        && alterColumn
        && constraintGuards
        && columnExpressions
        && admission
        && checkConstraints
        && updateData
        && insertSelect
        && uniqueConstraints
        && tableRead
        && customFields
        && sharding
        && isolation
        && constraints
        && typedStatements
        && comments
        && storedObjects
        && reported;
}

// The scratch folder (if one was made) must be gone too.
ok = scratch.Remove() && ok;
if (args is ["all"]) ok = await EveryArea.RunAsync(provider) && ok;
Console.WriteLine(ok ? "demo ok" : "demo FAILED");
return ok ? 0 : 1;
