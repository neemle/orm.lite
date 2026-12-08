using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-286 on a real engine: the composite PRIMARY KEY and named UNIQUE constraints a host writes inside CreateTable, and the
// UNIQUE constraint it adds to an existing table (plain and with ifNotExists), run by the migration runner and read back through
// the provider's own catalogue. The two engine classes pass in only how to connect and what turns enforcement on for a connection;
// every body runs unchanged on SQLite (the table is rebuilt) and on PostgreSQL (one native statement), and the few facts that
// are one engine's are guarded by the provider's id.
internal sealed class UniqueConstraintScenario(
    DbDataSource source,
    ISqlProvider provider,
    Func<DbConnection> open,
    string? enforce)
{
    private bool Postgres => provider.Id == "postgres";

    private static readonly string[] Fixture =
    [
        "CREATE TABLE uc_parent (id integer NOT NULL, code text, CONSTRAINT pk_up PRIMARY KEY (id), CONSTRAINT uq_pcode UNIQUE (code))",
        "CREATE TABLE uc_t (id integer NOT NULL, a integer, b integer, c text, CONSTRAINT pk_ut PRIMARY KEY (id), "
            + "CONSTRAINT ck_uc CHECK (a IS NULL OR a >= 0), CONSTRAINT fk_ut FOREIGN KEY (b) REFERENCES uc_parent (id))",
        "INSERT INTO uc_parent (id, code) VALUES (1, 'x'), (2, 'y')",
        "INSERT INTO uc_t (id, a, b, c) VALUES (1, 1, 1, 'p'), (2, 1, 2, 'q'), (3, 2, 1, 'r')",
        "CREATE INDEX ix_uc_a ON uc_t (a)",
        "CREATE VIEW uc_v AS SELECT id, a FROM uc_t",
        "CREATE TABLE uc_child (id integer NOT NULL, tid integer, CONSTRAINT pk_uch PRIMARY KEY (id), "
            + "CONSTRAINT fk_uch FOREIGN KEY (tid) REFERENCES uc_t (id))",
        "INSERT INTO uc_child (id, tid) VALUES (1, 1), (2, 3)",
    ];

    private static readonly string[] Names =
        ["pk_ut", "ck_uc", "fk_ut", "uq_ab", "uq_a", "uq_new", "uq_dup", "uq_never", "uq_g1", "uq_g2"];

    private int _version;

    private MigrationContribution Contribution(Action<MigrationBuilder> up)
    {
        var builder = new MigrationBuilder(provider);
        up(builder);
        return MigrationContribution.Of("8" + (++_version).ToString("D3", CultureInfo.InvariantCulture) + "_unique", Reversibility.Reversible, builder.Nodes);
    }

    private Task RunAsync(Action<MigrationBuilder> up) => MigrationRunner.RunAsync(source, provider, [Contribution(up)]);

    private async Task<Exception> RefusedAsync(Action<MigrationBuilder> up)
    {
        var refusal = await Record.ExceptionAsync(() => RunAsync(up));
        Assert.NotNull(refusal);
        return refusal;
    }

    private async Task SetupAsync()
    {
        await RunAsync(b => b.CreateTable("uc_boot", t => t.Column("id", ColumnType.Int32)));
        foreach (var statement in Fixture) await ExecAsync(statement);
        if (!Postgres)
            await ExecAsync("CREATE TRIGGER tr_uc AFTER INSERT ON uc_t BEGIN SELECT 1; END");
    }

    // What the catalogue and the engine say about the table of the fixture: its constraints by name, its columns, its indexes, the stored
    // schema text of the engine, the rows of both tables and the migration history. Two snapshots equal means nothing changed.
    private async Task<string> SnapshotAsync(string table = "uc_t", bool history = true, bool text = true)
    {
        var lines = new List<string>();
        foreach (var name in Names) lines.Add(table + "." + name + "=" + (await ConstraintAsync(table, name))?.Kind);
        await using var connection = open();
        await connection.OpenAsync();
        var catalog = provider.CreateCatalog(connection);
        foreach (var column in await catalog.ColumnsAsync(table)) lines.Add("col " + column.Name + " " + column.NativeType + " " + column.Nullable + " " + column.KeyPosition);
        foreach (var index in await catalog.IndexesAsync(table)) lines.Add("ix " + index.Name + " " + index.Unique + " " + string.Join(",", index.Terms));
        if (Postgres)
            lines.Add(await TextAsync("SELECT coalesce(string_agg(conname || ':' || contype::text, ',' ORDER BY conname), '') FROM pg_constraint WHERE conrelid = '" + table + "'::regclass"));
        else if (text)
            lines.Add(await TextAsync("SELECT coalesce(group_concat(sql, '|'), '') FROM sqlite_schema WHERE tbl_name = '" + table + "'"));
        lines.Add("rows " + await CountAsync("SELECT count(*) FROM " + table) + "/" + await CountAsync("SELECT count(*) FROM uc_child"));
        if (history) lines.Add("history " + await CountAsync("SELECT count(*) FROM schema_migrations"));
        return string.Join("\n", lines);
    }

    // I1: a composite key written in CreateTable: key positions follow the call order (not the declaration order), a duplicate pair
    // is the engine's unique violation, a pair that differs in one column is accepted. PostgreSQL names the key <table>_pkey and the
    // lookup finds it; SQLite keeps no name for it, so the lookup answers null (the documented limit).
    public async Task CompositeKeyAsync()
    {
        await RunAsync(b => b.CreateTable("uc_comp", t => t
            .Column("a", ColumnType.Int32, nullable: false)
            .Column("b", ColumnType.Int32, nullable: false)
            .Column("v", ColumnType.Text)
            .PrimaryKey("b", "a")));

        await using (var connection = open())
        {
            await connection.OpenAsync();
            var columns = (await provider.CreateCatalog(connection).ColumnsAsync("uc_comp")).ToDictionary(c => c.Name, c => c.KeyPosition);
            Assert.Equal(2, columns["a"]);
            Assert.Equal(1, columns["b"]);
            Assert.Equal(0, columns["v"]);
        }
        Assert.Equal(Postgres ? new CatalogConstraint("uc_comp_pkey", CatalogConstraintKind.PrimaryKey) : null, await ConstraintAsync("uc_comp", "uc_comp_pkey"));
        Assert.Null(await ConstraintAsync("uc_comp", "pk_uc_comp"));

        await ExecAsync("INSERT INTO uc_comp (a, b, v) VALUES (1, 2, 'x')");
        await ExecAsync("INSERT INTO uc_comp (a, b, v) VALUES (1, 3, 'y')");
        await ExecAsync("INSERT INTO uc_comp (a, b, v) VALUES (2, 2, 'z')");
        var duplicate = await ViolationAsync("INSERT INTO uc_comp (a, b, v) VALUES (1, 2, 'dup')");

        Assert.Equal(ConstraintViolationKind.Unique, duplicate.Kind);
        if (Postgres) Assert.Equal("uc_comp_pkey", duplicate.ConstraintName);
        Assert.Equal(3L, await CountAsync("SELECT count(*) FROM uc_comp"));
    }

    // I1 (the builder table is the entity table): the builder's key is the one EntityStatements writes, so the same keys are read.
    public async Task KeyPositionFollowsCallOrderAsync()
    {
        await RunAsync(b => b.CreateTable("uc_order", t => t
            .Column("x", ColumnType.Int32, nullable: false)
            .Column("y", ColumnType.Int32, nullable: false)
            .Column("z", ColumnType.Int32, nullable: false)
            .PrimaryKey("z", "x", "y")));

        await using var connection = open();
        await connection.OpenAsync();
        var columns = (await provider.CreateCatalog(connection).ColumnsAsync("uc_order")).ToDictionary(c => c.Name, c => c.KeyPosition);

        Assert.Equal((1, 2, 3), (columns["z"], columns["x"], columns["y"]));
    }

    // I2: a named UNIQUE constraint in CreateTable: the lookup reports Unique, a repeated tuple is refused (PostgreSQL names the
    // constraint), tuples that differ in one column and tuples with a NULL in any column repeat freely, and the column order is the
    // call order, read by the test itself from the engine (pg_constraint.conkey, the stored table text).
    public async Task UniqueInCreateTableAsync()
    {
        await RunAsync(b => b.CreateTable("uc_u", t => t
            .Column("id", ColumnType.Int32, nullable: false, primaryKey: true)
            .Column("a", ColumnType.Int32)
            .Column("b", ColumnType.Int32)
            .Unique("uq_ba", "b", "a")));

        Assert.Equal(new CatalogConstraint("uq_ba", CatalogConstraintKind.Unique), await ConstraintAsync("uc_u", "uq_ba"));
        await ExecAsync("INSERT INTO uc_u (id, a, b) VALUES (1, 1, 1), (2, 1, 2), (3, 2, 1)");
        var duplicate = await ViolationAsync("INSERT INTO uc_u (id, a, b) VALUES (4, 1, 1)");
        await ExecAsync("INSERT INTO uc_u (id, a, b) VALUES (5, NULL, 1), (6, NULL, 1), (7, 1, NULL), (8, 1, NULL), (9, NULL, NULL), (10, NULL, NULL)");

        Assert.Equal(ConstraintViolationKind.Unique, duplicate.Kind);
        if (Postgres) Assert.Equal("uq_ba", duplicate.ConstraintName);
        Assert.Equal(9L, await CountAsync("SELECT count(*) FROM uc_u"));
        Assert.Equal(
            "b,a",
            Postgres
                ? await TextAsync(
                    "SELECT string_agg(a.attname, ',' ORDER BY k.ord) FROM pg_constraint c CROSS JOIN LATERAL unnest(c.conkey) WITH ORDINALITY AS k(attnum, ord) "
                    + "JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k.attnum WHERE c.conname = 'uq_ba'")
                : (await TextAsync("SELECT sql FROM sqlite_schema WHERE name = 'uc_u'")) is var stored && stored.Contains("CONSTRAINT \"uq_ba\" UNIQUE (\"b\", \"a\")", StringComparison.Ordinal) ? "b,a" : "not found");
    }

    // I3: an existing table. PostgreSQL adds the constraint natively; SQLite rebuilds the table and puts back its indexes, view,
    // trigger and child foreign keys, with the rows. A repeated tuple is refused afterwards.
    public async Task AddOverRowsAsync()
    {
        await SetupAsync();

        await RunAsync(b => b.AddUniqueConstraint("uc_t", "uq_ab", ["a", "b"]));

        Assert.Equal(new CatalogConstraint("uq_ab", CatalogConstraintKind.Unique), await ConstraintAsync("uc_t", "uq_ab"));
        Assert.Equal(3L, await CountAsync("SELECT count(*) FROM uc_t"));
        Assert.Equal(new CatalogConstraint("pk_ut", CatalogConstraintKind.PrimaryKey), await ConstraintAsync("uc_t", "pk_ut"));
        Assert.Equal(new CatalogConstraint("ck_uc", CatalogConstraintKind.Check), await ConstraintAsync("uc_t", "ck_uc"));
        Assert.Equal(new CatalogConstraint("fk_ut", CatalogConstraintKind.ForeignKey), await ConstraintAsync("uc_t", "fk_ut"));
        var duplicate = await ViolationAsync("INSERT INTO uc_t (id, a, b, c) VALUES (10, 1, 1, 'dup')");
        Assert.Equal(ConstraintViolationKind.Unique, duplicate.Kind);
        if (Postgres) Assert.Equal("uq_ab", duplicate.ConstraintName);
        await ExecAsync("INSERT INTO uc_t (id, a, b, c) VALUES (11, 2, 2, 'ok')");
        await ExecAsync("INSERT INTO uc_t (id, a, b, c) VALUES (12, NULL, 1, 'n1'), (13, NULL, 1, 'n2')");
        Assert.Equal(6L, await CountAsync("SELECT count(*) FROM uc_t"));

        await using var connection = open();
        await connection.OpenAsync();
        var catalog = provider.CreateCatalog(connection);
        Assert.Contains(await catalog.IndexesAsync("uc_t"), i => i.Name == "ix_uc_a");
        Assert.Contains(await catalog.ForeignKeysAsync("uc_child"), k => k.Name == "fk_uch" && k.ReferencedTable == "uc_t");
        Assert.Equal(new CatalogConstraint("fk_uch", CatalogConstraintKind.ForeignKey), await catalog.ConstraintAsync("uc_child", "fk_uch"));
        Assert.Contains(await catalog.ForeignKeysAsync("uc_t"), k => k.Name == "fk_ut");
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM uc_child"));
        if (!Postgres)
        {
            Assert.Equal(3L, await CountAsync("SELECT count(*) FROM sqlite_schema WHERE name IN ('ix_uc_a', 'uc_v', 'tr_uc')"));
            Assert.Equal(0L, await CountAsync("SELECT count(*) FROM pragma_foreign_key_check"));
        }
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM uc_v WHERE id = 1"));
    }

    // I3: a single-column add; and a column order that is the call order.
    public async Task AddSingleColumnAndOrderAsync()
    {
        await SetupAsync();

        await RunAsync(b => b.AddUniqueConstraint("uc_t", "uq_a", "c").AddUniqueConstraint("uc_t", "uq_ab", ["b", "a"]));

        Assert.Equal(new CatalogConstraint("uq_a", CatalogConstraintKind.Unique), await ConstraintAsync("uc_t", "uq_a"));
        Assert.Equal(
            "b,a",
            Postgres
                ? await TextAsync(
                    "SELECT string_agg(a.attname, ',' ORDER BY k.ord) FROM pg_constraint c CROSS JOIN LATERAL unnest(c.conkey) WITH ORDINALITY AS k(attnum, ord) "
                    + "JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k.attnum WHERE c.conname = 'uq_ab'")
                : (await TextAsync("SELECT sql FROM sqlite_schema WHERE name = 'uc_t'")) is var stored && stored.Contains("CONSTRAINT \"uq_ab\" UNIQUE (\"b\", \"a\")", StringComparison.Ordinal) ? "b,a" : "not found");
        var duplicate = await ViolationAsync("INSERT INTO uc_t (id, a, b, c) VALUES (10, 7, 1, 'p')");
        Assert.Equal(ConstraintViolationKind.Unique, duplicate.Kind);
    }

    // I3: what the add refuses changes nothing: rows that repeat the tuple (the engine's own error), a name that any constraint of
    // the table carries (any kind), a column the table does not have, a table that does not exist; the unit rolls back.
    public async Task RefusalsChangeNothingAsync()
    {
        await SetupAsync();
        await ExecAsync("INSERT INTO uc_t (id, a, b, c) VALUES (4, 1, 1, 'repeat')");
        var before = await SnapshotAsync();

        var repeats = await RefusedAsync(b => b.AddUniqueConstraint("uc_t", "uq_dup", ["a", "b"]));
        Assert.Equal(before, await SnapshotAsync());

        foreach (var name in new[] { "pk_ut", "ck_uc", "fk_ut" })
        {
            await RefusedAsync(b => b.AddUniqueConstraint("uc_t", name, ["c"]));
            Assert.Equal(before, await SnapshotAsync());
        }
        await RefusedAsync(b => b.AddUniqueConstraint("uc_t", "uq_never", ["ghost"]));
        Assert.Equal(before, await SnapshotAsync());
        await RefusedAsync(b => b.AddUniqueConstraint("uc_none", "uq_never", ["a"]));
        Assert.Equal(before, await SnapshotAsync());
        await RefusedAsync(b => b.AddUniqueConstraint("uc_t", "uq_never", ["c"]).AddUniqueConstraint("uc_t", "uq_dup", ["a", "b"]));
        Assert.Equal(before, await SnapshotAsync());
        Assert.Null(await ConstraintAsync("uc_t", "uq_never"));
        Assert.NotNull(repeats);
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM uc_t WHERE id = 4"));
    }

    // I3, PostgreSQL: the constraint name is also the name of an index in the schema, so a name that another relation carries is the
    // server's error and nothing changes.
    public async Task NameHeldByAnotherRelationAsync()
    {
        await SetupAsync();
        await ExecAsync("CREATE TABLE uc_other (z integer)");
        await ExecAsync("CREATE INDEX uq_taken ON uc_other (z)");
        var before = await SnapshotAsync();

        var refusal = await RefusedAsync(b => b.AddUniqueConstraint("uc_t", "uq_taken", ["a", "b"]));

        Assert.Contains("uq_taken", refusal.ToString(), StringComparison.Ordinal);
        Assert.Equal(before, await SnapshotAsync());
    }

    // I4: ifNotExists adds nothing when the table already carries a constraint of that name, of any kind (name only); on SQLite
    // nothing is rebuilt, which the unchanged rowids show; run twice, and twice in one migration, the catalogue is what the first
    // run left.
    public async Task GuardedAsync()
    {
        await SetupAsync();
        await ExecAsync("CREATE TABLE uc_ids (a integer, b integer)");
        await ExecAsync("INSERT INTO uc_ids (a, b) VALUES (1, 1), (2, 2), (3, 3)");
        await ExecAsync("DELETE FROM uc_ids WHERE a = 2");
        Assert.Equal(Postgres ? "" : "1,3", Postgres ? "" : await TextAsync("SELECT group_concat(rowid) FROM uc_ids"));
        var before = await SnapshotAsync(history: false);

        await RunAsync(b => b
            .AddUniqueConstraint("uc_t", "pk_ut", ["a"], ifNotExists: true)
            .AddUniqueConstraint("uc_t", "ck_uc", "a", true)
            .AddUniqueConstraint("uc_t", "fk_ut", ["b", "a"], ifNotExists: true));
        Assert.Equal(before, await SnapshotAsync(history: false));

        await RunAsync(b => b.AddUniqueConstraint("uc_ids", "uq_ids", ["a", "b"], ifNotExists: true));
        Assert.Equal(new CatalogConstraint("uq_ids", CatalogConstraintKind.Unique), await ConstraintAsync("uc_ids", "uq_ids"));
        var first = await SnapshotAsync("uc_ids", history: false);
        if (!Postgres) Assert.Equal("1,2", await TextAsync("SELECT group_concat(rowid) FROM uc_ids"));
        await RunAsync(b => b.AddUniqueConstraint("uc_ids", "uq_ids", ["a", "b"], ifNotExists: true));
        Assert.Equal(first, await SnapshotAsync("uc_ids", history: false));
        if (!Postgres) Assert.Equal("1,2", await TextAsync("SELECT group_concat(rowid) FROM uc_ids"));

        await RunAsync(b => b
            .AddUniqueConstraint("uc_t", "uq_g1", ["c"], ifNotExists: true)
            .AddUniqueConstraint("uc_t", "uq_g1", ["c"], ifNotExists: true)
            .AddUniqueConstraint("uc_t", "uq_g2", "c", ifNotExists: true));
        Assert.NotNull(await ConstraintAsync("uc_t", "uq_g1"));
        Assert.NotNull(await ConstraintAsync("uc_t", "uq_g2"));
    }

    // I4 (SQLite): a guarded add that is skipped leaves the rows' rowids as they are (nothing is rebuilt), and a plain add compacts them.
    public async Task GuardedSkipKeepsRowidsAsync()
    {
        await SetupAsync();
        await ExecAsync("CREATE TABLE uc_ids (a integer, b integer, CONSTRAINT uq_have UNIQUE (b))");
        await ExecAsync("INSERT INTO uc_ids (a, b) VALUES (1, 1), (2, 2), (3, 3)");
        await ExecAsync("DELETE FROM uc_ids WHERE a = 2");
        Assert.Equal("1,3", await TextAsync("SELECT group_concat(rowid) FROM uc_ids"));

        await RunAsync(b => b.AddUniqueConstraint("uc_ids", "uq_have", ["a"], ifNotExists: true));
        Assert.Equal("1,3", await TextAsync("SELECT group_concat(rowid) FROM uc_ids"));

        await RunAsync(b => b.AddUniqueConstraint("uc_ids", "uq_a", "a"));
        Assert.Equal("1,2", await TextAsync("SELECT group_concat(rowid) FROM uc_ids"));
    }

    // I5: the derived Down of a plain add drops the constraint (and on PostgreSQL its backing index) and leaves the columns and the
    // indexes as they were; a guarded add has no derived Down and its revert is refused.
    public async Task DerivedDownAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync(history: false, text: false);
        var builder = new MigrationBuilder(provider).AddUniqueConstraint("uc_t", "uq_ab", ["a", "b"]);
        var plain = MigrationContribution.Of("9800_plain", Reversibility.Reversible, builder.Nodes);

        await MigrationRunner.RunAsync(source, provider, [plain]);
        Assert.NotNull(await ConstraintAsync("uc_t", "uq_ab"));
        if (Postgres) Assert.Equal(1L, await CountAsync("SELECT count(*) FROM pg_indexes WHERE indexname = 'uq_ab'"));
        await MigrationRunner.RevertAsync(source, provider, plain);

        Assert.Null(await ConstraintAsync("uc_t", "uq_ab"));
        if (Postgres) Assert.Equal(0L, await CountAsync("SELECT count(*) FROM pg_indexes WHERE indexname = 'uq_ab'"));
        Assert.Equal(before, await SnapshotAsync(history: false, text: false));

        var guardedUp = new MigrationBuilder(provider).AddUniqueConstraint("uc_t", "uq_ab", ["a", "b"], ifNotExists: true);
        var guarded = MigrationContribution.Of("9801_guarded", Reversibility.Reversible, guardedUp.Nodes);
        await MigrationRunner.RunAsync(source, provider, [guarded]);
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RevertAsync(source, provider, guarded));

        Assert.NotNull(refusal);
        Assert.Contains("no Down", refusal.Message, StringComparison.Ordinal);
        Assert.NotNull(await ConstraintAsync("uc_t", "uq_ab"));
    }

    // I5: the kind-checked inverse refuses a name that now carries another kind and drops nothing; DropConstraint (any kind) still
    // drops it. ifExists does not make the refusal go away.
    public async Task KindCheckedInverseAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync();

        foreach (var ifExists in new[] { false, true })
        {
            var refusal = await RefusedAsync(b => b.Add(new DropConstraint("uc_t", "ck_uc", ifExists) { OnlyKind = CatalogConstraintKind.Unique }));
            Assert.Contains("DropConstraint", refusal.ToString(), StringComparison.Ordinal);
            Assert.Equal(before, await SnapshotAsync());
        }
        // The inverse the library derives for a strict add of a unique constraint named like the check: it refuses the name too.
        var inverse = MigrationOps.Inverse(new AddConstraint("uc_t", new UniqueDef("ck_uc", [new ColumnRef("a")])))!;
        await RefusedAsync(b => b.Add(inverse));
        Assert.Equal(before, await SnapshotAsync());
        await RefusedAsync(b => b.Add(new DropConstraint("uc_t", "pk_ut") { OnlyKind = CatalogConstraintKind.Unique }));
        await RefusedAsync(b => b.Add(new DropConstraint("uc_t", "fk_ut") { OnlyKind = CatalogConstraintKind.Unique }));
        Assert.Equal(before, await SnapshotAsync());

        await RunAsync(b => b.AddUniqueConstraint("uc_t", "uq_ab", ["a", "b"]));
        await RunAsync(b => b.Add(new DropConstraint("uc_t", "uq_ab") { OnlyKind = CatalogConstraintKind.Unique }));
        Assert.Null(await ConstraintAsync("uc_t", "uq_ab"));
        await RunAsync(b => b.Add(new DropConstraint("uc_t", "uq_ab", true) { OnlyKind = CatalogConstraintKind.Unique }));
        await RunAsync(b => b.DropConstraint("uc_t", "ck_uc", false));
        Assert.Null(await ConstraintAsync("uc_t", "ck_uc"));
    }

    // I5: DropConstraint (with ifExists) of a constraint made by CreateTable or by the add drops it on both engines and, on PostgreSQL,
    // its backing index leaves the schema.
    public async Task DropOfMadeConstraintsAsync()
    {
        await RunAsync(b => b.CreateTable("uc_d", t => t
            .Column("id", ColumnType.Int32, nullable: false, primaryKey: true)
            .Column("a", ColumnType.Int32)
            .Column("b", ColumnType.Int32)
            .Unique("uq_made", "a", "b")));
        await RunAsync(b => b.AddUniqueConstraint("uc_d", "uq_added", "b"));
        if (Postgres) Assert.Equal(2L, await CountAsync("SELECT count(*) FROM pg_indexes WHERE indexname IN ('uq_made', 'uq_added')"));

        await RunAsync(b => b.DropConstraint("uc_d", "uq_made", true).DropConstraint("uc_d", "uq_added", true));

        Assert.Null(await ConstraintAsync("uc_d", "uq_made"));
        Assert.Null(await ConstraintAsync("uc_d", "uq_added"));
        if (Postgres) Assert.Equal(0L, await CountAsync("SELECT count(*) FROM pg_indexes WHERE indexname IN ('uq_made', 'uq_added')"));
        await ExecAsync("INSERT INTO uc_d (id, a, b) VALUES (1, 1, 1), (2, 1, 1)");
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM uc_d"));
    }

    // I3: the library's own tables are refused by name before the unit begins.
    public async Task LibraryTablesAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync();

        foreach (var table in new[] { "schema_migrations", "row_history" })
        {
            var refusal = await RefusedAsync(b => b.AddUniqueConstraint(table, "uq_lib", ["version"]));
            Assert.IsType<LibraryOwnedObjectException>(refusal);
        }
        Assert.Equal(before, await SnapshotAsync());
    }

    // I6 (c): AddForeignKey over two columns references a composite key made by PrimaryKey and a unique constraint made by Unique.
    public async Task ForeignKeysToBuilderKeysAsync()
    {
        await RunAsync(b => b
            .CreateTable("uc_pk2", t => t
                .Column("a", ColumnType.Int32, nullable: false)
                .Column("b", ColumnType.Int32, nullable: false)
                .PrimaryKey("a", "b"))
            .CreateTable("uc_uq2", t => t
                .Column("id", ColumnType.Int32, nullable: false, primaryKey: true)
                .Column("a", ColumnType.Int32, nullable: false)
                .Column("b", ColumnType.Int32, nullable: false)
                .Unique("uq_uq2", "a", "b"))
            .CreateTable("uc_ref", t => t
                .Column("id", ColumnType.Int32, nullable: false, primaryKey: true)
                .Column("x", ColumnType.Int32, nullable: false)
                .Column("y", ColumnType.Int32, nullable: false)));
        await ExecAsync("INSERT INTO uc_pk2 (a, b) VALUES (1, 2)");
        await ExecAsync("INSERT INTO uc_uq2 (id, a, b) VALUES (1, 3, 4)");

        await RunAsync(b => b
            .AddCompositeForeignKey("fk_ref_pk", "uc_ref", ["x", "y"], "uc_pk2", ["a", "b"])
            .AddCompositeForeignKey("fk_ref_uq", "uc_ref", ["x", "y"], "uc_uq2", ["a", "b"]));

        Assert.Equal(new CatalogConstraint("fk_ref_pk", CatalogConstraintKind.ForeignKey), await ConstraintAsync("uc_ref", "fk_ref_pk"));
        Assert.Equal(new CatalogConstraint("fk_ref_uq", CatalogConstraintKind.ForeignKey), await ConstraintAsync("uc_ref", "fk_ref_uq"));
    }

    private async Task<ConstraintViolationException> ViolationAsync(string sql)
    {
        var failure = await Record.ExceptionAsync(() => ExecAsync(sql));
        var driver = Assert.IsAssignableFrom<DbException>(failure);
        return Assert.IsType<ConstraintViolationException>(provider.ClassifyConstraintViolation(driver));
    }

    private async Task<CatalogConstraint?> ConstraintAsync(string table, string name)
    {
        await using var connection = open();
        await connection.OpenAsync();
        return await provider.CreateCatalog(connection).ConstraintAsync(table, name);
    }

    private async Task ExecAsync(string sql)
    {
        await using var connection = open();
        await connection.OpenAsync();
        if (enforce is not null) await RunAsync(connection, enforce);
        await RunAsync(connection, sql);
    }

    private static async Task RunAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var connection = open();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    private async Task<string> TextAsync(string sql)
    {
        await using var connection = open();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture) ?? "";
    }
}
