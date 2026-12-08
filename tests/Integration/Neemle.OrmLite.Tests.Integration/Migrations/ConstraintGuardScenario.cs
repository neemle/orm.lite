using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-277 on a real engine: the guarded constraint operations a host writes with MigrationBuilder (AddForeignKey with
// ifNotExists, DropForeignKey and DropConstraint with ifExists), run by the migration runner on tables that carry named
// table-level constraints, and read back through the provider's own catalogue. The two engine classes pass in only what
// differs between them: how to connect, what turns enforcement on for a connection, and what the engine's refusal of a row
// with no parent looks like. Every body here runs on SQLite (a table rebuild) and on PostgreSQL (one statement, or none)
// unchanged; the few facts that are one engine's are guarded by the provider's id.
internal sealed class ConstraintGuardScenario(
    DbDataSource source,
    ISqlProvider provider,
    Func<DbConnection> open,
    string? enforce,
    Func<Exception, bool> isForeignKeyViolation)
{
    private bool Postgres => provider.Id == "postgres";

    private static readonly string[] Fixture =
    [
        "CREATE TABLE ck_parent (id integer NOT NULL, code text, CONSTRAINT pk_p PRIMARY KEY (id), CONSTRAINT uq_code UNIQUE (code))",
        "CREATE TABLE ck_child (id integer NOT NULL, pid integer, n integer, CONSTRAINT pk_c PRIMARY KEY (id), "
            + "CONSTRAINT fk_child FOREIGN KEY (pid) REFERENCES ck_parent (id), CONSTRAINT ck_n CHECK (n > 0), CONSTRAINT uq_n UNIQUE (n))",
        "INSERT INTO ck_parent (id, code) VALUES (1, 'a'), (2, 'b')",
        "INSERT INTO ck_child (id, pid, n) VALUES (1, 1, 1), (2, 2, 2)",
    ];

    private static readonly (string Table, string Name)[] Names =
    [
        ("ck_parent", "pk_p"), ("ck_parent", "uq_code"), ("ck_child", "pk_c"), ("ck_child", "fk_child"),
        ("ck_child", "ck_n"), ("ck_child", "uq_n"), ("ck_child", "fk_re"), ("ck_child", "fk_new"), ("ck_child", "fk_down"),
    ];

    private int _version;

    private MigrationContribution Contribution(Action<MigrationBuilder> up)
    {
        var builder = new MigrationBuilder(provider);
        up(builder);
        return MigrationContribution.Of("9" + (++_version).ToString("D3", CultureInfo.InvariantCulture) + "_guard", Reversibility.Reversible, builder.Nodes);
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
        foreach (var statement in Fixture) await ExecAsync(statement);
    }

    // What the catalogue says about the constraints this scenario names, the keys of the child and its columns, and how many
    // rows each table holds: two snapshots equal means the schema and the data are what they were.
    private async Task<string> SnapshotAsync()
    {
        var lines = new List<string>();
        foreach (var (table, name) in Names)
            lines.Add(table + "." + name + "=" + (await ConstraintAsync(table, name))?.Kind);
        await using var connection = open();
        await connection.OpenAsync();
        var catalog = provider.CreateCatalog(connection);
        foreach (var key in await catalog.ForeignKeysAsync("ck_child"))
            lines.Add("fk " + key.Name + " (" + string.Join(",", key.Columns) + ") -> " + key.ReferencedTable + " (" + string.Join(",", key.ReferencedColumns) + ") " + key.OnDelete + "/" + key.OnUpdate);
        foreach (var column in await catalog.ColumnsAsync("ck_child")) lines.Add("col " + column.Name + " " + column.NativeType + " " + column.Nullable);
        lines.Add("rows " + await CountAsync("SELECT count(*) FROM ck_parent") + "/" + await CountAsync("SELECT count(*) FROM ck_child"));
        return string.Join("\n", lines);
    }

    // I1: the lookup answers the right kind for each of the four, and null for what is not a constraint of that table.
    public async Task LookupAsync()
    {
        await SetupAsync();

        Assert.Equal(new CatalogConstraint("pk_p", CatalogConstraintKind.PrimaryKey), await ConstraintAsync("ck_parent", "pk_p"));
        Assert.Equal(new CatalogConstraint("uq_code", CatalogConstraintKind.Unique), await ConstraintAsync("ck_parent", "uq_code"));
        Assert.Equal(new CatalogConstraint("pk_c", CatalogConstraintKind.PrimaryKey), await ConstraintAsync("ck_child", "pk_c"));
        Assert.Equal(new CatalogConstraint("fk_child", CatalogConstraintKind.ForeignKey), await ConstraintAsync("ck_child", "fk_child"));
        Assert.Equal(new CatalogConstraint("ck_n", CatalogConstraintKind.Check), await ConstraintAsync("ck_child", "ck_n"));
        Assert.Equal(new CatalogConstraint("uq_n", CatalogConstraintKind.Unique), await ConstraintAsync("ck_child", "uq_n"));

        Assert.Null(await ConstraintAsync("ck_child", "nope"));
        Assert.Null(await ConstraintAsync("ck_child", "pk_p"));
        Assert.Null(await ConstraintAsync("no_such_table", "pk_p"));
        Assert.Equal(await ServerHasNotNullRowsAsync() ? CatalogConstraintKind.NotNull : null, (await ConstraintAsync("ck_parent", "ck_parent_id_not_null"))?.Kind);

        if (Postgres)
        {
            Assert.Null(await ConstraintAsync("ck_child", "FK_CHILD"));
            Assert.Null(await ConstraintAsync("CK_CHILD", "fk_child"));
        }
        else
        {
            Assert.Equal(new CatalogConstraint("fk_child", CatalogConstraintKind.ForeignKey), await ConstraintAsync("CK_CHILD", "FK_CHILD"));
        }
    }

    // I1, the engine's own difference: the primary key the library writes for CreateTable has a name on PostgreSQL and none
    // on SQLite, where only a named table-level constraint can be found.
    public async Task LibraryPrimaryKeyAsync()
    {
        await RunAsync(b => b.CreateTable("made", t => t.Column("id", ColumnType.Int64, false, true).Column("v", ColumnType.Int32)));

        Assert.Null(await ConstraintAsync("made", "pk_made"));
        if (Postgres)
            Assert.Equal(new CatalogConstraint("made_pkey", CatalogConstraintKind.PrimaryKey), await ConstraintAsync("made", "made_pkey"));
        else
            Assert.Null(await ConstraintAsync("made", "made_pkey"));
        await RunAsync(b => b.DropConstraint("made", "made_pkey", true));
        Assert.Null(await ConstraintAsync("made", "made_pkey"));
    }

    // I2: a guarded add whose name exists, of any kind, is a no-op; an absent name adds the key and the engine enforces it.
    public async Task GuardedAddAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync();

        await RunAsync(
            b => b.AddForeignKeyWithActions("fk_child", "ck_child", "pid", "ck_parent", "id", ifNotExists: true));
        Assert.Equal(before, await SnapshotAsync());
        await RunAsync(b => b.AddForeignKeyWithActions("uq_n", "ck_child", "n", "ck_parent", "id", ifNotExists: true));
        Assert.Equal(before, await SnapshotAsync());
        await RunAsync(b => b.AddForeignKeyWithActions("pk_c", "ck_child", "n", "ck_parent", "id", ReferentialAction.Cascade, ifNotExists: true));
        Assert.Equal(before, await SnapshotAsync());

        await RunAsync(b => b.AddForeignKeyWithActions("fk_new", "ck_child", "n", "ck_parent", "id", ReferentialAction.Cascade, ifNotExists: true));

        Assert.Equal(new CatalogConstraint("fk_new", CatalogConstraintKind.ForeignKey), await ConstraintAsync("ck_child", "fk_new"));
        await using var connection = open();
        await connection.OpenAsync();
        var key = Assert.Single(await provider.CreateCatalog(connection).ForeignKeysAsync("ck_child"), k => k.Name == "fk_new");
        Assert.Equal(["n"], key.Columns);
        Assert.Equal(ReferentialAction.Cascade, key.OnDelete);
        var refusal = await Record.ExceptionAsync(() => ExecAsync("INSERT INTO ck_child (id, pid, n) VALUES (9, 1, 99)"));
        Assert.True(refusal is not null && isForeignKeyViolation(refusal), "the engine did not enforce the added key: " + refusal);
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM ck_child"));
        await ExecAsync("INSERT INTO ck_parent (id, code) VALUES (3, 'c')");
        await ExecAsync("INSERT INTO ck_child (id, pid, n) VALUES (3, 1, 3)");
        Assert.Equal(3L, await CountAsync("SELECT count(*) FROM ck_child"));
    }

    // I2: an absent table is the engine's error, with the guard on.
    public async Task GuardedAddOnAbsentTableAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync();

        await RefusedAsync(
            b => b.AddForeignKeyWithActions("fk_x", "no_such_table", "pid", "ck_parent", "id", ifNotExists: true));
        await RefusedAsync(b => b.DropConstraint("no_such_table", "uq_n", true));
        await RefusedAsync(b => b.DropForeignKeyGuarded("fk_child", "no_such_table", true));

        Assert.Equal(before, await SnapshotAsync());
    }

    // I3: with ifExists a present constraint is dropped and an absent one is a no-op; without it the absence is the engine's
    // error and nothing changes.
    public async Task DropsAsync()
    {
        await SetupAsync();

        await RunAsync(b => b.DropConstraint("ck_child", "ck_n", true));
        Assert.Null(await ConstraintAsync("ck_child", "ck_n"));
        await ExecAsync("INSERT INTO ck_child (id, pid, n) VALUES (3, 1, -5)");
        var settled = await SnapshotAsync();

        await RunAsync(b => b.DropConstraint("ck_child", "ck_n", true));
        Assert.Equal(settled, await SnapshotAsync());
        await RefusedAsync(b => b.DropConstraint("ck_child", "ck_n", false));
        await RefusedAsync(b => b.DropForeignKey("nope", "ck_child"));
        Assert.Equal(settled, await SnapshotAsync());

        // DropForeignKey drops foreign keys only: a unique or check constraint of that name is refused by name on both engines.
        foreach (var ifExists in new[] { false, true })
        {
            await RefusedAsync(b => b.DropForeignKeyGuarded("uq_n", "ck_child", ifExists));
            await RefusedAsync(b => b.DropForeignKeyGuarded("pk_c", "ck_child", ifExists));
        }
        Assert.Equal(settled, await SnapshotAsync());

        await RunAsync(b => b.DropForeignKeyGuarded("fk_child", "ck_child", true));
        Assert.Null(await ConstraintAsync("ck_child", "fk_child"));
        await ExecAsync("INSERT INTO ck_child (id, pid, n) VALUES (4, 77, 4)");
        var afterKey = await SnapshotAsync();
        await RunAsync(b => b.DropForeignKeyGuarded("fk_child", "ck_child", true));
        Assert.Equal(afterKey, await SnapshotAsync());
        await RefusedAsync(b => b.DropForeignKeyGuarded("fk_child", "ck_child", false));

        await RunAsync(b => b.DropConstraint("ck_child", "uq_n", true).DropConstraint("ck_child", "pk_c", false));
        Assert.Null(await ConstraintAsync("ck_child", "uq_n"));
        Assert.Null(await ConstraintAsync("ck_child", "pk_c"));
        Assert.Equal(4L, await CountAsync("SELECT count(*) FROM ck_child"));
        await ExecAsync("INSERT INTO ck_child (id, pid, n) VALUES (4, 1, 4)");
        Assert.Equal(5L, await CountAsync("SELECT count(*) FROM ck_child"));
    }

    // I3: a unique or primary key a foreign key depends on is not dropped: the engine refuses and the unit changes nothing.
    public async Task DropOfAReferencedKeyAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync();

        await RefusedAsync(b => b.DropConstraint("ck_parent", "pk_p", false));
        await RefusedAsync(b => b.DropConstraint("ck_parent", "pk_p", true));

        Assert.Equal(before, await SnapshotAsync());
        Assert.Equal(new CatalogConstraint("pk_p", CatalogConstraintKind.PrimaryKey), await ConstraintAsync("ck_parent", "pk_p"));
    }

    // I3, PostgreSQL: dropping a unique constraint takes its backing index with it.
    public async Task UniqueDropRemovesItsIndexAsync()
    {
        await SetupAsync();
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM pg_indexes WHERE indexname = 'uq_code'"));

        await RunAsync(b => b.DropConstraint("ck_parent", "uq_code", true));

        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM pg_indexes WHERE indexname = 'uq_code'"));
        Assert.Null(await ConstraintAsync("ck_parent", "uq_code"));
    }

    // I4 (AC5): the same body in two migration versions leaves the schema the first one left, and so does the body written
    // twice in one migration.
    public async Task RerunAsync()
    {
        await SetupAsync();
        void Body(MigrationBuilder b) => b
            .AddForeignKeyWithActions(
                "fk_re", "ck_child", "n", "ck_parent", "id", ReferentialAction.SetNull, ifNotExists: true)
            .DropConstraint("ck_child", "uq_n", true)
            .DropForeignKeyGuarded("fk_gone", "ck_child", true);

        await RunAsync(Body);
        var first = await SnapshotAsync();
        Assert.Contains("ck_child.fk_re=ForeignKey", first, StringComparison.Ordinal);
        Assert.Contains("ck_child.uq_n=\n", first + "\n", StringComparison.Ordinal);

        await RunAsync(Body);
        Assert.Equal(first, await SnapshotAsync());
        await RunAsync(b => { Body(b); Body(b); });
        Assert.Equal(first, await SnapshotAsync());
        Assert.Equal(3L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version LIKE '9%_guard'"));
    }

    // I4 (section 803 F-1): no Down is derived for a guarded add, because whether it added the key is decided at run time and a
    // rollback must never drop a key the migration did not create. Where the key already existed the Up is a no-op and the
    // revert of a migration with no Down of its own is refused and leaves the key; with a Down the author writes (which knows
    // it owns the key) the revert drops it, and a Down that finds it gone does not fail.
    public async Task DownOfAGuardedAddAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync();
        var existing = new MigrationBuilder(provider);
        existing.AddForeignKeyWithActions("fk_child", "ck_child", "pid", "ck_parent", "id", ifNotExists: true);
        var skipped = MigrationContribution.Of("9900_skipped", Reversibility.Reversible, existing.Nodes);

        await MigrationRunner.RunAsync(source, provider, [skipped]);
        Assert.Equal(before, await SnapshotAsync());
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RevertAsync(source, provider, skipped));

        Assert.NotNull(refusal);
        Assert.Contains("no Down", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(before, await SnapshotAsync());
        Assert.Equal(new CatalogConstraint("fk_child", CatalogConstraintKind.ForeignKey), await ConstraintAsync("ck_child", "fk_child"));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version = '9900_skipped'"));

        var owned = new MigrationBuilder(provider);
        owned.AddForeignKeyWithActions("fk_down", "ck_child", "n", "ck_parent", "id", ifNotExists: true);
        var up = MigrationContribution.Of(
            "9901_owned", Reversibility.Reversible, owned.Nodes,
            b => b.DropForeignKeyGuarded("fk_down", "ck_child", true));

        await MigrationRunner.RunAsync(source, provider, [up]);
        Assert.NotNull(await ConstraintAsync("ck_child", "fk_down"));
        await MigrationRunner.RevertAsync(source, provider, up);
        Assert.Equal(before, await SnapshotAsync());

        await MigrationRunner.RunAsync(source, provider, [up]);
        await RunAsync(b => b.DropForeignKeyGuarded("fk_down", "ck_child", true));
        Assert.Null(await ConstraintAsync("ck_child", "fk_down"));
        await MigrationRunner.RevertAsync(source, provider, up);
        Assert.Equal(before, await SnapshotAsync());
    }

    // I1 (section 803 F-2): a constraint written inline on a column with CONSTRAINT <name> is found by the lookup, so a guarded
    // add over its name is a no-op, and a drop by name cuts it out and keeps the rows and the other constraints.
    public async Task InlineConstraintsAsync()
    {
        await SetupAsync();
        await ExecAsync(
            "CREATE TABLE ck_inl (id integer NOT NULL CONSTRAINT pk_inl PRIMARY KEY, pid integer CONSTRAINT fk_inl REFERENCES ck_parent (id), "
            + "v integer CONSTRAINT uq_inl UNIQUE CONSTRAINT ck_inl_pos CHECK (v > 0))");
        await ExecAsync("INSERT INTO ck_inl (id, pid, v) VALUES (1, 1, 10), (2, 2, 20)");

        Assert.Equal(new CatalogConstraint("pk_inl", CatalogConstraintKind.PrimaryKey), await ConstraintAsync("ck_inl", "pk_inl"));
        Assert.Equal(new CatalogConstraint("fk_inl", CatalogConstraintKind.ForeignKey), await ConstraintAsync("ck_inl", "fk_inl"));
        Assert.Equal(new CatalogConstraint("uq_inl", CatalogConstraintKind.Unique), await ConstraintAsync("ck_inl", "uq_inl"));
        Assert.Equal(new CatalogConstraint("ck_inl_pos", CatalogConstraintKind.Check), await ConstraintAsync("ck_inl", "ck_inl_pos"));

        await RunAsync(
            b => b.AddForeignKeyWithActions("fk_inl", "ck_inl", "pid", "ck_parent", "id", ifNotExists: true));
        Assert.Single(await ForeignKeysAsync("ck_inl"));

        await RunAsync(b => b.DropForeignKeyGuarded("fk_inl", "ck_inl", true));
        Assert.Null(await ConstraintAsync("ck_inl", "fk_inl"));
        await ExecAsync("INSERT INTO ck_inl (id, pid, v) VALUES (3, 99, 30)");
        await RunAsync(b => b.DropConstraint("ck_inl", "ck_inl_pos", true).DropConstraint("ck_inl", "uq_inl", false));
        Assert.Null(await ConstraintAsync("ck_inl", "ck_inl_pos"));
        Assert.Null(await ConstraintAsync("ck_inl", "uq_inl"));
        Assert.NotNull(await ConstraintAsync("ck_inl", "pk_inl"));
        await ExecAsync("INSERT INTO ck_inl (id, pid, v) VALUES (4, 99, 30)");
        await ExecAsync("INSERT INTO ck_inl (id, pid, v) VALUES (5, 99, -1)");
        await RunAsync(b => b.DropConstraint("ck_inl", "pk_inl", false));
        Assert.Null(await ConstraintAsync("ck_inl", "pk_inl"));
        await ExecAsync("INSERT INTO ck_inl (id, pid, v) VALUES (1, 99, 1)");
        Assert.Equal(6L, await CountAsync("SELECT count(*) FROM ck_inl"));
        await RunAsync(b => b.DropConstraint("ck_inl", "gone", true));
    }

    // I1 (section 803 F-4), PostgreSQL: an exclusion constraint is found by its name, so a guarded add over it is a no-op,
    // DropForeignKey refuses it by name and DropConstraint drops it.
    public async Task ExclusionConstraintAsync()
    {
        await SetupAsync();
        await ExecAsync("CREATE TABLE ck_ex (id integer NOT NULL, r int4range, CONSTRAINT ex_r EXCLUDE USING gist (r WITH &&))");

        Assert.Equal(new CatalogConstraint("ex_r", CatalogConstraintKind.Exclusion), await ConstraintAsync("ck_ex", "ex_r"));
        await RunAsync(b => b.AddForeignKeyWithActions("ex_r", "ck_ex", "id", "ck_parent", "id", ifNotExists: true));
        Assert.Equal(new CatalogConstraint("ex_r", CatalogConstraintKind.Exclusion), await ConstraintAsync("ck_ex", "ex_r"));
        Assert.Empty(await ForeignKeysAsync("ck_ex"));
        var refusal = await RefusedAsync(b => b.DropForeignKeyGuarded("ex_r", "ck_ex", true));
        Assert.Contains("DropConstraint", refusal.Message, StringComparison.Ordinal);

        await RunAsync(b => b.DropConstraint("ck_ex", "ex_r", true));
        Assert.Null(await ConstraintAsync("ck_ex", "ex_r"));
    }

    // Section 803 round 2, R2-F1: a plain add of a name that an inline constraint already carries is refused on both engines, and
    // the pre-existing key is still there afterwards (a later derived Down of the plain add would otherwise cut it).
    public async Task PlainAddOverAnInlineNameAsync()
    {
        await SetupAsync();
        await ExecAsync("CREATE TABLE ck_p1 (a integer CONSTRAINT fk_x REFERENCES ck_parent (id), b integer)");

        await RefusedAsync(b => b.AddForeignKey("fk_x", "ck_p1", "b", "ck_parent", "id"));

        var key = Assert.Single(await ForeignKeysAsync("ck_p1"));
        Assert.Equal(["a"], key.Columns);
        Assert.Equal(new CatalogConstraint("fk_x", CatalogConstraintKind.ForeignKey), await ConstraintAsync("ck_p1", "fk_x"));
        await RunAsync(b => b.AddForeignKeyWithActions("fk_x", "ck_p1", "b", "ck_parent", "id", ifNotExists: true));
        Assert.Equal(["a"], Assert.Single(await ForeignKeysAsync("ck_p1")).Columns);
    }

    // Section 803 round 2, R2-F3, SQLite: a column that carries the same name on a NOT NULL and on a UNIQUE keeps its NOT NULL
    // when the constraint is dropped by that name; a name two constraints carry is refused.
    public async Task DuplicateNameInOneColumnAsync()
    {
        await ExecAsync("CREATE TABLE ck_p3 (id integer NOT NULL, c TEXT CONSTRAINT k NOT NULL CONSTRAINT k UNIQUE)");
        await ExecAsync("INSERT INTO ck_p3 (id, c) VALUES (1, 'a')");

        await RunAsync(b => b.DropConstraint("ck_p3", "k", false));

        Assert.Null(await ConstraintAsync("ck_p3", "k"));
        await ExecAsync("INSERT INTO ck_p3 (id, c) VALUES (2, 'a')");
        Assert.NotNull(await Record.ExceptionAsync(() => ExecAsync("INSERT INTO ck_p3 (id, c) VALUES (3, NULL)")));

        await ExecAsync("CREATE TABLE ck_p3b (id integer, c integer CONSTRAINT k UNIQUE, d integer CONSTRAINT k CHECK (d > 0))");
        var refusal = await RefusedAsync(b => b.DropConstraint("ck_p3b", "k", true));
        Assert.Contains("2 constraints named 'k'", refusal.Message, StringComparison.Ordinal);
        Assert.NotNull(await ConstraintAsync("ck_p3b", "k"));
    }

    // Section 803 round 2, R2-F2, PostgreSQL: the server cuts a name to 63 bytes, so a drop with a longer name must not reach it:
    // the bare DropForeignKey is length-checked as every drop form is, and the unique constraint of the cut name survives.
    public async Task LongDropNameAsync()
    {
        await SetupAsync();
        var fits = new string('k', 63);
        await ExecAsync("ALTER TABLE ck_child ADD CONSTRAINT " + fits + " UNIQUE (pid, n)");

        foreach (var drop in new Action<MigrationBuilder>[]
        {
            b => b.DropForeignKey(fits + "x", "ck_child"),
            b => b.DropForeignKeyGuarded(fits + "x", "ck_child", true),
            b => b.DropConstraint("ck_child", fits + "x", true),
        })
            Assert.IsType<IdentifierTooLongException>(await RefusedAsync(drop));

        Assert.Equal(new CatalogConstraint(fits, CatalogConstraintKind.Unique), await ConstraintAsync("ck_child", fits));
    }

    // Section 803 round 2, R2-F4, PostgreSQL: from version 18 a NOT NULL is a constraint row of its own (kind NotNull): the lookup
    // finds it, a guarded add over its name is a no-op and DropForeignKey refuses it by name, pointing at AlterColumn.
    public async Task NotNullRowsAsync()
    {
        await SetupAsync();
        if (!await ServerHasNotNullRowsAsync())
        {
            Assert.Null(await ConstraintAsync("ck_parent", "ck_parent_id_not_null"));
            return;
        }

        Assert.Equal(new CatalogConstraint("ck_parent_id_not_null", CatalogConstraintKind.NotNull), await ConstraintAsync("ck_parent", "ck_parent_id_not_null"));
        await RunAsync(b => b.AddForeignKeyWithActions("ck_parent_id_not_null", "ck_parent", "id", "ck_parent", "id", ifNotExists: true));
        Assert.Empty(await ForeignKeysAsync("ck_parent"));
        foreach (var ifExists in new[] { false, true })
        {
            var refusal = await RefusedAsync(
                b => b.DropForeignKeyGuarded("ck_parent_id_not_null", "ck_parent", ifExists));
            Assert.Contains("AlterColumn", refusal.Message, StringComparison.Ordinal);
        }
        Assert.NotNull(await ConstraintAsync("ck_parent", "ck_parent_id_not_null"));
    }

    private async Task<bool> ServerHasNotNullRowsAsync() =>
        Postgres && await CountAsync("SELECT current_setting('server_version_num')::int / 10000") >= 18;

    // I3 (section 803 F-3): the library's own tables keep their constraints: the refusal is the owned-name one, before any
    // statement, and nothing changes.
    public async Task LibraryTablesAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync();

        foreach (var table in new[] { "schema_migrations", "row_history" })
        {
            Assert.IsType<LibraryOwnedObjectException>(await RefusedAsync(b => b.DropConstraint(table, "any_name", true)));
            Assert.IsType<LibraryOwnedObjectException>(await RefusedAsync(b => b.DropForeignKey("any_name", table)));
        }

        Assert.Equal(before, await SnapshotAsync());
    }

    // I6: a unit that fails after a guarded add leaves the constraint absent, and one that adds the same key twice in one
    // unit adds it once (the second read sees the first's work).
    public async Task UnitAtomicityAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync();

        await RefusedAsync(b => b
            .AddForeignKeyWithActions("fk_new", "ck_child", "n", "ck_parent", "id", ifNotExists: true)
            .DropConstraint("ck_child", "does_not_exist", false));

        Assert.Equal(before, await SnapshotAsync());
        Assert.Null(await ConstraintAsync("ck_child", "fk_new"));

        await RunAsync(b => b
            .AddForeignKeyWithActions("fk_new", "ck_child", "n", "ck_parent", "id", ifNotExists: true)
            .AddForeignKeyWithActions("fk_new", "ck_child", "n", "ck_parent", "id", ifNotExists: true));
        Assert.Equal(new CatalogConstraint("fk_new", CatalogConstraintKind.ForeignKey), await ConstraintAsync("ck_child", "fk_new"));
    }

    // I5, SQLite: the rebuild keeps the rows and leaves no row that breaks a key; a named table-level primary key drops and the
    // table stays usable; a WITHOUT ROWID table's primary key is refused by name and nothing changes.
    public async Task RebuildAsync()
    {
        await SetupAsync();
        await ExecAsync("CREATE TABLE ck_solo (id integer NOT NULL, v text, CONSTRAINT pk_solo PRIMARY KEY (id))");
        await ExecAsync("INSERT INTO ck_solo (id, v) VALUES (1, 'a'), (2, 'b')");
        await ExecAsync("CREATE TABLE ck_wr (id integer NOT NULL, v text, CONSTRAINT pk_wr PRIMARY KEY (id)) WITHOUT ROWID");
        await ExecAsync("INSERT INTO ck_wr (id, v) VALUES (1, 'a')");

        await RunAsync(b => b.AddForeignKeyWithActions("fk_re", "ck_child", "n", "ck_parent", "id", ifNotExists: true));
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM ck_child"));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM pragma_foreign_key_check"));
        await RunAsync(b => b.DropConstraint("ck_child", "fk_re", true));
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM ck_child"));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM pragma_foreign_key_check"));

        await RunAsync(b => b.DropConstraint("ck_solo", "pk_solo", false));
        Assert.Null(await ConstraintAsync("ck_solo", "pk_solo"));
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM ck_solo"));
        await ExecAsync("INSERT INTO ck_solo (id, v) VALUES (1, 'again')");
        Assert.Equal(3L, await CountAsync("SELECT count(*) FROM ck_solo"));

        var refusal = await RefusedAsync(b => b.DropConstraint("ck_wr", "pk_wr", false));
        Assert.Contains("WITHOUT ROWID", refusal.ToString(), StringComparison.Ordinal);
        Assert.Equal(new CatalogConstraint("pk_wr", CatalogConstraintKind.PrimaryKey), await ConstraintAsync("ck_wr", "pk_wr"));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM ck_wr"));
        await RefusedAsync(b => b.DropConstraint("ck_wr", "pk_wr", true));
    }

    private async Task<IReadOnlyList<CatalogForeignKey>> ForeignKeysAsync(string table)
    {
        await using var connection = open();
        await connection.OpenAsync();
        return await provider.CreateCatalog(connection).ForeignKeysAsync(table);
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
}
