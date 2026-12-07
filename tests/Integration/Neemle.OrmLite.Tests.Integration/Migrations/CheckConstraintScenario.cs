using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-281 on a real engine: the CHECK constraints a host writes inside CreateTable (table level and on a column), and the check it
// adds to or drops from an existing table (plain and guarded), run by the migration runner and read back through the provider's own
// catalogue. The two engine classes pass in only how to connect and what turns enforcement on for a connection; every body runs
// unchanged on SQLite (the table is rebuilt) and on PostgreSQL (one native statement), and the few facts that are one engine's are
// guarded by the provider's id.
internal sealed class CheckConstraintScenario(
    DbDataSource source,
    ISqlProvider provider,
    Func<DbConnection> open,
    string? enforce)
{
    private bool Postgres => provider.Id == "postgres";

    private static readonly string[] Fixture =
    [
        "CREATE TABLE cc_parent (id integer NOT NULL, code text, CONSTRAINT pk_cp PRIMARY KEY (id), CONSTRAINT uq_pcode UNIQUE (code))",
        "CREATE TABLE cc_t (id integer NOT NULL, a integer, b integer, c text, CONSTRAINT pk_ct PRIMARY KEY (id), "
            + "CONSTRAINT uq_ct UNIQUE (c), CONSTRAINT ck_old CHECK (a IS NULL OR a >= 0), CONSTRAINT fk_ct FOREIGN KEY (b) REFERENCES cc_parent (id))",
        "INSERT INTO cc_parent (id, code) VALUES (1, 'x'), (2, 'y')",
        "INSERT INTO cc_t (id, a, b, c) VALUES (1, 1, 1, 'p'), (2, 1, 2, 'q'), (3, 2, 1, 'r')",
        "CREATE INDEX ix_cc_a ON cc_t (a)",
        "CREATE VIEW cc_v AS SELECT id, a FROM cc_t",
        "CREATE TABLE cc_child (id integer NOT NULL, tid integer, CONSTRAINT pk_cch PRIMARY KEY (id), "
            + "CONSTRAINT fk_cch FOREIGN KEY (tid) REFERENCES cc_t (id))",
        "INSERT INTO cc_child (id, tid) VALUES (1, 1), (2, 3)",
    ];

    private static readonly string[] Names =
        ["pk_ct", "uq_ct", "ck_old", "fk_ct", "ck_new", "ck_dup", "ck_never", "ck_g1", "ck_g2", "ck_gone", "fk_cc2"];

    private int _version;

    private MigrationContribution Contribution(Action<MigrationBuilder> up)
    {
        var builder = new MigrationBuilder(provider);
        up(builder);
        return MigrationContribution.Of("7" + (++_version).ToString("D3", CultureInfo.InvariantCulture) + "_check", Reversibility.Reversible, builder.Nodes);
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
        await RunAsync(b => b.CreateTable("cc_boot", t => t.Column("id", ColumnType.Int32)));
        foreach (var statement in Fixture) await ExecAsync(statement);
        if (!Postgres)
            await ExecAsync("CREATE TRIGGER tr_cc AFTER INSERT ON cc_t BEGIN SELECT 1; END");
    }

    private static ColumnValue C(string column) => ColumnValue.Column(column);

    private static ColumnValue I(long value) => ColumnValue.Integer(value);

    private async Task<string> SnapshotAsync(string table = "cc_t", bool history = true, bool text = true)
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
        lines.Add("rows " + await CountAsync("SELECT count(*) FROM " + table) + (table == "cc_t" ? "/" + await CountAsync("SELECT count(*) FROM cc_child") : ""));
        if (history) lines.Add("history " + await CountAsync("SELECT count(*) FROM schema_migrations"));
        return string.Join("\n", lines);
    }

    // I1: a check written in CreateTable at the table level and on a column: a violating insert is a ConstraintViolationException of
    // kind Check (named on PostgreSQL), a row that satisfies and a row whose predicate is NULL are accepted, the catalogue reports both
    // names as Check, and SQLite keeps the library's own unnamed inline CHECKs (a document that is no JSON is refused).
    public async Task CreateTableAsync()
    {
        await RunAsync(b => b.CreateTable("cc_c", t => t
            .Column("id", ColumnType.Int32, nullable: false, primaryKey: true)
            .Column("a", ColumnType.Int32)
            .Column("b", ColumnType.Int32)
            .Column("code", ColumnType.Text)
            .JsonbColumn("doc")
            .ColumnCheck("a", "ck_col_a", ColumnPredicate.GreaterOrEqual(C("a"), I(0)))
            .Check("ck_tab_ab", ColumnPredicate.LessOrEqual(C("a"), C("b")))
            .Check("ck_tab_code", ColumnPredicate.GreaterOrEqual(ColumnValue.Length(C("code")), I(2)))));

        Assert.Equal(new CatalogConstraint("ck_col_a", CatalogConstraintKind.Check), await ConstraintAsync("cc_c", "ck_col_a"));
        Assert.Equal(new CatalogConstraint("ck_tab_ab", CatalogConstraintKind.Check), await ConstraintAsync("cc_c", "ck_tab_ab"));
        Assert.Equal(new CatalogConstraint("ck_tab_code", CatalogConstraintKind.Check), await ConstraintAsync("cc_c", "ck_tab_code"));
        await ExecAsync("INSERT INTO cc_c (id, a, b, code, doc) VALUES (1, 1, 2, 'ab', '{}')");
        await ExecAsync("INSERT INTO cc_c (id, a, b, code, doc) VALUES (2, NULL, 5, NULL, '{}')");
        await ExecAsync("INSERT INTO cc_c (id, a, b, code, doc) VALUES (3, 4, NULL, 'xyz', '{}')");

        var column = await ViolationAsync("INSERT INTO cc_c (id, a, b, code, doc) VALUES (4, -1, 2, 'ab', '{}')");
        var table = await ViolationAsync("INSERT INTO cc_c (id, a, b, code, doc) VALUES (5, 5, 2, 'ab', '{}')");
        var other = await ViolationAsync("INSERT INTO cc_c (id, a, b, code, doc) VALUES (6, 1, 2, 'x', '{}')");

        Assert.All(new[] { column, table, other }, v => Assert.Equal(ConstraintViolationKind.Check, v.Kind));
        if (Postgres)
        {
            Assert.Equal("ck_col_a", column.ConstraintName);
            Assert.Equal("ck_tab_ab", table.ConstraintName);
            Assert.Equal("ck_tab_code", other.ConstraintName);
        }
        Assert.Equal(3L, await CountAsync("SELECT count(*) FROM cc_c"));
        Assert.NotNull(await Record.ExceptionAsync(() => ExecAsync("INSERT INTO cc_c (id, a, b, code, doc) VALUES (7, 1, 2, 'ab', 'not json')")));
        Assert.Equal(3L, await CountAsync("SELECT count(*) FROM cc_c"));
    }

    // I1 (SQLite): the library's decimal-fit and JSON-validity inline CHECKs stay in the stored text beside the named column check.
    public async Task InlineChecksKeptAsync()
    {
        await RunAsync(b => b.CreateTable("cc_k", t => t
            .Column("id", ColumnType.Int32, nullable: false, primaryKey: true)
            .DecimalColumn("price", 12, 2)
            .JsonbColumn("doc")
            .ColumnCheck("price", "ck_price", ColumnPredicate.GreaterOrEqual(C("price"), ColumnValue.Decimal(0m)))
            .ColumnCheck("doc", "ck_doc", ColumnPredicate.IsNotNull(C("doc")))));

        if (!Postgres)
        {
            var stored = await TextAsync("SELECT sql FROM sqlite_schema WHERE name = 'cc_k'");
            Assert.Contains("json_valid(\"doc\")", stored, StringComparison.Ordinal);
            Assert.Contains("orm_decimal_fits(\"price\", 12, 2)", stored, StringComparison.Ordinal);
            Assert.Contains("CONSTRAINT \"ck_price\" CHECK", stored, StringComparison.Ordinal);
        }
        // The library's connection registers the decimal functions the stored text calls, so the rows go in through the migration runner.
        string[] columns = ["id", "price", "doc"];
        await MigrationRunner.ApplyAsync(source, provider, new MigrationBuilder(provider).InsertData("cc_k", columns, [1L, 1.50m, "{}"]).Nodes);
        var negative = await Record.ExceptionAsync(() => MigrationRunner.ApplyAsync(source, provider, new MigrationBuilder(provider).InsertData("cc_k", columns, [2L, -0.01m, "{}"]).Nodes));
        var violation = Assert.IsType<ConstraintViolationException>(provider.ClassifyConstraintViolation(Assert.IsAssignableFrom<DbException>(Unwrap(negative))));
        Assert.Equal(ConstraintViolationKind.Check, violation.Kind);
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM cc_k"));
    }

    // I2: an existing table. PostgreSQL adds the check natively; SQLite rebuilds the table and puts back its indexes, view, trigger and
    // child foreign keys, with the rows and every earlier constraint; the check is enforced; a later rebuild (AddForeignKey) keeps it.
    public async Task AddOverRowsAsync()
    {
        await SetupAsync();

        await RunAsync(b => b.AddCheckConstraint("cc_t", "ck_new", ColumnPredicate.GreaterOrEqual(C("a"), I(1))));

        Assert.Equal(new CatalogConstraint("ck_new", CatalogConstraintKind.Check), await ConstraintAsync("cc_t", "ck_new"));
        Assert.Equal(3L, await CountAsync("SELECT count(*) FROM cc_t"));
        Assert.Equal(new CatalogConstraint("pk_ct", CatalogConstraintKind.PrimaryKey), await ConstraintAsync("cc_t", "pk_ct"));
        Assert.Equal(new CatalogConstraint("uq_ct", CatalogConstraintKind.Unique), await ConstraintAsync("cc_t", "uq_ct"));
        Assert.Equal(new CatalogConstraint("ck_old", CatalogConstraintKind.Check), await ConstraintAsync("cc_t", "ck_old"));
        Assert.Equal(new CatalogConstraint("fk_ct", CatalogConstraintKind.ForeignKey), await ConstraintAsync("cc_t", "fk_ct"));
        var violation = await ViolationAsync("INSERT INTO cc_t (id, a, b, c) VALUES (10, 0, 1, 'z')");
        Assert.Equal(ConstraintViolationKind.Check, violation.Kind);
        if (Postgres) Assert.Equal("ck_new", violation.ConstraintName);
        await ExecAsync("INSERT INTO cc_t (id, a, b, c) VALUES (11, 2, 2, 'ok')");
        await ExecAsync("INSERT INTO cc_t (id, a, b, c) VALUES (12, NULL, 1, 'n1')");
        Assert.Equal(5L, await CountAsync("SELECT count(*) FROM cc_t"));

        await using (var connection = open())
        {
            await connection.OpenAsync();
            var catalog = provider.CreateCatalog(connection);
            Assert.Contains(await catalog.IndexesAsync("cc_t"), i => i.Name == "ix_cc_a");
            Assert.Contains(await catalog.ForeignKeysAsync("cc_child"), k => k.Name == "fk_cch" && k.ReferencedTable == "cc_t");
        }
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM cc_child"));
        if (!Postgres)
        {
            Assert.Equal(3L, await CountAsync("SELECT count(*) FROM sqlite_schema WHERE name IN ('ix_cc_a', 'cc_v', 'tr_cc')"));
            Assert.Equal(0L, await CountAsync("SELECT count(*) FROM pragma_foreign_key_check"));
            Assert.Contains("CONSTRAINT \"ck_new\" CHECK (\"a\" >= 1)", await TextAsync("SELECT sql FROM sqlite_schema WHERE name = 'cc_t'"), StringComparison.Ordinal);
        }
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM cc_v WHERE id = 1"));

        await RunAsync(b => b.AddCompositeForeignKey("fk_cc2", "cc_t", ["a"], "cc_parent", ["id"]));

        Assert.Equal(new CatalogConstraint("ck_new", CatalogConstraintKind.Check), await ConstraintAsync("cc_t", "ck_new"));
        Assert.Equal(new CatalogConstraint("fk_cc2", CatalogConstraintKind.ForeignKey), await ConstraintAsync("cc_t", "fk_cc2"));
        Assert.Equal(ConstraintViolationKind.Check, (await ViolationAsync("INSERT INTO cc_t (id, a, b, c) VALUES (13, 0, 1, 'w')")).Kind);
        if (!Postgres)
            Assert.Contains("CONSTRAINT \"ck_new\" CHECK (\"a\" >= 1)", await TextAsync("SELECT sql FROM sqlite_schema WHERE name = 'cc_t'"), StringComparison.Ordinal);
    }

    // I2: what the add refuses changes nothing: rows that violate it (the engine's own error), a name that any constraint of the table
    // carries (any kind), a column the table does not have, a table that does not exist; the unit rolls back, a valid first operation too.
    public async Task RefusalsChangeNothingAsync()
    {
        await SetupAsync();
        await ExecAsync("INSERT INTO cc_t (id, a, b, c) VALUES (4, 0, 1, 'zero')");
        var before = await SnapshotAsync();

        await RefusedAsync(b => b.AddCheckConstraint("cc_t", "ck_dup", ColumnPredicate.GreaterOrEqual(C("a"), I(1))));
        Assert.Equal(before, await SnapshotAsync());
        foreach (var name in new[] { "pk_ct", "uq_ct", "ck_old", "fk_ct" })
        {
            await RefusedAsync(b => b.AddCheckConstraint("cc_t", name, ColumnPredicate.GreaterOrEqual(C("a"), I(-5))));
            Assert.Equal(before, await SnapshotAsync());
        }
        await RefusedAsync(b => b.AddCheckConstraint("cc_t", "ck_never", ColumnPredicate.GreaterOrEqual(C("ghost"), I(0))));
        Assert.Equal(before, await SnapshotAsync());
        await RefusedAsync(b => b.AddCheckConstraint("cc_none", "ck_never", ColumnPredicate.GreaterOrEqual(C("a"), I(0))));
        Assert.Equal(before, await SnapshotAsync());
        await RefusedAsync(b => b
            .AddCheckConstraint("cc_t", "ck_never", ColumnPredicate.GreaterOrEqual(C("a"), I(-5)))
            .AddCheckConstraint("cc_t", "ck_dup", ColumnPredicate.GreaterOrEqual(C("a"), I(1))));
        Assert.Equal(before, await SnapshotAsync());
        Assert.Null(await ConstraintAsync("cc_t", "ck_never"));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM cc_t WHERE id = 4"));
    }

    // I3: DropCheckConstraint drops a check by name only: a unique, foreign key or primary key carrying the name is refused by name,
    // with and without ifExists, and stays; an absent name is a no-op with ifExists and an error without it; after the drop a row the
    // check refused is accepted.
    public async Task DropAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync();

        foreach (var name in new[] { "uq_ct", "fk_ct", "pk_ct" })
            foreach (var ifExists in new[] { false, true })
            {
                var refusal = await RefusedAsync(b => b.DropCheckConstraint("cc_t", name, ifExists));
                Assert.Contains("DropConstraint", refusal.ToString(), StringComparison.Ordinal);
                Assert.Equal(before, await SnapshotAsync());
            }
        await RefusedAsync(b => b.DropCheckConstraint("cc_t", "ck_gone"));
        Assert.Equal(before, await SnapshotAsync());
        await RefusedAsync(b => b.DropCheckConstraint("cc_none", "ck_old", true));
        Assert.Equal(before, await SnapshotAsync());

        var noop = await SnapshotAsync(history: false);
        await RunAsync(b => b.DropCheckConstraint("cc_t", "ck_gone", true));
        Assert.Equal(noop, await SnapshotAsync(history: false));

        Assert.Equal(ConstraintViolationKind.Check, (await ViolationAsync("INSERT INTO cc_t (id, a, b, c) VALUES (10, -5, 1, 'neg')")).Kind);
        await RunAsync(b => b.DropCheckConstraint("cc_t", "ck_old"));

        Assert.Null(await ConstraintAsync("cc_t", "ck_old"));
        Assert.Equal(new CatalogConstraint("uq_ct", CatalogConstraintKind.Unique), await ConstraintAsync("cc_t", "uq_ct"));
        Assert.Equal(new CatalogConstraint("fk_ct", CatalogConstraintKind.ForeignKey), await ConstraintAsync("cc_t", "fk_ct"));
        await ExecAsync("INSERT INTO cc_t (id, a, b, c) VALUES (10, -5, 1, 'neg')");
        Assert.Equal(4L, await CountAsync("SELECT count(*) FROM cc_t"));
    }

    // I3: an inline CONSTRAINT n CHECK clause of a column is cut with the column's other clauses kept (NOT NULL, DEFAULT).
    public async Task DropInlineAsync()
    {
        await ExecAsync("CREATE TABLE cc_inl (id integer NOT NULL, a integer CONSTRAINT ck_inl CHECK (a >= 0) NOT NULL DEFAULT 1, CONSTRAINT pk_cci PRIMARY KEY (id))");
        await ExecAsync("INSERT INTO cc_inl (id, a) VALUES (1, 5)");
        Assert.Equal(new CatalogConstraint("ck_inl", CatalogConstraintKind.Check), await ConstraintAsync("cc_inl", "ck_inl"));

        await RunAsync(b => b.DropCheckConstraint("cc_inl", "ck_inl"));

        Assert.Null(await ConstraintAsync("cc_inl", "ck_inl"));
        await ExecAsync("INSERT INTO cc_inl (id, a) VALUES (2, -3)");
        await ExecAsync("INSERT INTO cc_inl (id) VALUES (3)");
        Assert.Equal("1", await TextAsync("SELECT a FROM cc_inl WHERE id = 3"));
        Assert.NotNull(await Record.ExceptionAsync(() => ExecAsync("INSERT INTO cc_inl (id, a) VALUES (4, NULL)")));
        Assert.Equal(3L, await CountAsync("SELECT count(*) FROM cc_inl"));
        if (!Postgres)
        {
            var stored = await TextAsync("SELECT sql FROM sqlite_schema WHERE name = 'cc_inl'");
            Assert.DoesNotContain("ck_inl", stored, StringComparison.Ordinal);
            Assert.Contains("NOT NULL DEFAULT 1", stored, StringComparison.Ordinal);
        }
    }

    // I4: ifNotExists adds nothing when the table already carries a constraint of that name, of any kind (name only); on SQLite nothing
    // is rebuilt (the stored text is byte-identical, the rowids unchanged); a body of a guarded add and a guarded drop run twice, and a
    // guarded add twice in one migration, leave the catalogue the first run left.
    public async Task GuardedAsync()
    {
        await SetupAsync();
        await ExecAsync("CREATE TABLE cc_ids (a integer, b integer)");
        await ExecAsync("INSERT INTO cc_ids (a, b) VALUES (1, 1), (2, 2), (3, 3)");
        await ExecAsync("DELETE FROM cc_ids WHERE a = 2");
        var before = await SnapshotAsync(history: false);

        await RunAsync(b => b
            .AddCheckConstraint("cc_t", "pk_ct", ColumnPredicate.GreaterOrEqual(C("a"), I(5)), ifNotExists: true)
            .AddCheckConstraint("cc_t", "uq_ct", ColumnPredicate.GreaterOrEqual(C("a"), I(5)), true)
            .AddCheckConstraint("cc_t", "ck_old", ColumnPredicate.GreaterOrEqual(C("a"), I(5)), ifNotExists: true)
            .AddCheckConstraint("cc_t", "fk_ct", ColumnPredicate.GreaterOrEqual(C("a"), I(5)), ifNotExists: true));
        Assert.Equal(before, await SnapshotAsync(history: false));

        void Body(MigrationBuilder b) => b
            .AddCheckConstraint("cc_ids", "ck_g1", ColumnPredicate.GreaterOrEqual(C("a"), I(1)), ifNotExists: true)
            .DropCheckConstraint("cc_ids", "ck_gone", ifExists: true);
        await RunAsync(Body);
        Assert.Equal(new CatalogConstraint("ck_g1", CatalogConstraintKind.Check), await ConstraintAsync("cc_ids", "ck_g1"));
        var first = await SnapshotAsync("cc_ids", history: false);
        if (!Postgres) Assert.Equal("1,2", await TextAsync("SELECT group_concat(rowid) FROM cc_ids"));
        await RunAsync(Body);
        Assert.Equal(first, await SnapshotAsync("cc_ids", history: false));
        if (!Postgres) Assert.Equal("1,2", await TextAsync("SELECT group_concat(rowid) FROM cc_ids"));

        await RunAsync(b => b
            .AddCheckConstraint("cc_t", "ck_g2", ColumnPredicate.GreaterOrEqual(C("a"), I(1)), ifNotExists: true)
            .AddCheckConstraint("cc_t", "ck_g2", ColumnPredicate.GreaterOrEqual(C("a"), I(1)), ifNotExists: true));
        Assert.Equal(new CatalogConstraint("ck_g2", CatalogConstraintKind.Check), await ConstraintAsync("cc_t", "ck_g2"));
    }

    // I4 (SQLite): a skipped guarded add keeps the rowids (nothing is rebuilt) and a plain add compacts them.
    public async Task GuardedSkipKeepsRowidsAsync()
    {
        await ExecAsync("CREATE TABLE cc_ids (a integer, b integer, CONSTRAINT ck_have CHECK (b > 0))");
        await ExecAsync("INSERT INTO cc_ids (a, b) VALUES (1, 1), (2, 2), (3, 3)");
        await ExecAsync("DELETE FROM cc_ids WHERE a = 2");
        Assert.Equal("1,3", await TextAsync("SELECT group_concat(rowid) FROM cc_ids"));

        await RunAsync(b => b.AddCheckConstraint("cc_ids", "ck_have", ColumnPredicate.GreaterOrEqual(C("a"), I(1)), ifNotExists: true));
        Assert.Equal("1,3", await TextAsync("SELECT group_concat(rowid) FROM cc_ids"));

        await RunAsync(b => b.AddCheckConstraint("cc_ids", "ck_a", ColumnPredicate.GreaterOrEqual(C("a"), I(1))));
        Assert.Equal("1,2", await TextAsync("SELECT group_concat(rowid) FROM cc_ids"));
    }

    // I4: the derived Down of a plain add drops the check and leaves the schema as it was; a guarded add has no derived Down and its
    // revert is refused; the kind-checked inverse refuses a name that now carries another kind and drops nothing.
    public async Task DerivedDownAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync(history: false, text: false);
        var plain = MigrationContribution.Of("9800_plain", Reversibility.Reversible,
            new MigrationBuilder(provider).AddCheckConstraint("cc_t", "ck_new", ColumnPredicate.GreaterOrEqual(C("a"), I(1))).Nodes);

        await MigrationRunner.RunAsync(source, provider, [plain]);
        Assert.NotNull(await ConstraintAsync("cc_t", "ck_new"));
        await MigrationRunner.RevertAsync(source, provider, plain);

        Assert.Null(await ConstraintAsync("cc_t", "ck_new"));
        Assert.Equal(before, await SnapshotAsync(history: false, text: false));

        var guarded = MigrationContribution.Of("9801_guarded", Reversibility.Reversible,
            new MigrationBuilder(provider).AddCheckConstraint("cc_t", "ck_new", ColumnPredicate.GreaterOrEqual(C("a"), I(1)), ifNotExists: true).Nodes);
        await MigrationRunner.RunAsync(source, provider, [guarded]);
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RevertAsync(source, provider, guarded));
        Assert.NotNull(refusal);
        Assert.Contains("no Down", refusal.Message, StringComparison.Ordinal);
        Assert.NotNull(await ConstraintAsync("cc_t", "ck_new"));

        var inverse = MigrationOps.Inverse(new AddConstraint("cc_t", new CheckDef("uq_ct", new BoolLit(true))))!;
        var wrongKind = await SnapshotAsync();
        await RefusedAsync(b => b.Add(inverse));
        Assert.Equal(wrongKind, await SnapshotAsync());
        Assert.Equal(new CatalogConstraint("uq_ct", CatalogConstraintKind.Unique), await ConstraintAsync("cc_t", "uq_ct"));
    }

    // I6: DropColumn of a column that carries a column-level check works on both engines and the check goes with it.
    public async Task DropColumnWithColumnCheckAsync()
    {
        await RunAsync(b => b.CreateTable("cc_dc", t => t
            .Column("id", ColumnType.Int32, nullable: false, primaryKey: true)
            .Column("a", ColumnType.Int32)
            .Column("b", ColumnType.Int32)
            .ColumnCheck("a", "ck_dc_a", ColumnPredicate.GreaterOrEqual(C("a"), I(0)))));
        await ExecAsync("INSERT INTO cc_dc (id, a, b) VALUES (1, 1, 1)");

        await RunAsync(b => b.DropColumn("cc_dc", "a"));

        Assert.Null(await ConstraintAsync("cc_dc", "ck_dc_a"));
        await using var connection = open();
        await connection.OpenAsync();
        Assert.DoesNotContain(await provider.CreateCatalog(connection).ColumnsAsync("cc_dc"), c => c.Name == "a");
    }

    // I6: DropColumn of a column that a TABLE-level check names is the engine's own behaviour, pinned as observed: PostgreSQL drops the
    // column and the check with it; SQLite refuses (the column is used in a table CHECK) and the unit changes nothing.
    public async Task DropColumnWithTableCheckAsync()
    {
        await RunAsync(b => b.CreateTable("cc_dt", t => t
            .Column("id", ColumnType.Int32, nullable: false, primaryKey: true)
            .Column("a", ColumnType.Int32)
            .Column("b", ColumnType.Int32)
            .Check("ck_dt", ColumnPredicate.LessOrEqual(C("a"), C("b")))));
        await ExecAsync("INSERT INTO cc_dt (id, a, b) VALUES (1, 1, 2)");
        var before = await SnapshotAsync("cc_dt");

        var refusal = await Record.ExceptionAsync(() => RunAsync(b => b.DropColumn("cc_dt", "a")));

        if (Postgres)
        {
            Assert.Null(refusal);
            Assert.Null(await ConstraintAsync("cc_dt", "ck_dt"));
        }
        else
        {
            Assert.NotNull(refusal);
            Assert.Equal(before, await SnapshotAsync("cc_dt"));
            Assert.Equal(new CatalogConstraint("ck_dt", CatalogConstraintKind.Check), await ConstraintAsync("cc_dt", "ck_dt"));
        }
    }

    // I7: the library's own tables are refused by name before the unit begins, for the add and every drop form.
    public async Task LibraryTablesAsync()
    {
        await SetupAsync();
        var before = await SnapshotAsync();

        foreach (var table in new[] { "schema_migrations", "row_history" })
        {
            Assert.IsType<LibraryOwnedObjectException>(await RefusedAsync(b => b.AddCheckConstraint(table, "ck_lib", ColumnPredicate.Always())));
            Assert.IsType<LibraryOwnedObjectException>(await RefusedAsync(b => b.AddCheckConstraint(table, "ck_lib", ColumnPredicate.Always(), true)));
            Assert.IsType<LibraryOwnedObjectException>(await RefusedAsync(b => b.DropCheckConstraint(table, "ck_lib")));
            Assert.IsType<LibraryOwnedObjectException>(await RefusedAsync(b => b.DropCheckConstraint(table, "ck_lib", true)));
        }
        Assert.Equal(before, await SnapshotAsync());
    }

    // I7: a name longer than the provider's limit is refused in every form on PostgreSQL before the unit begins, 63 bytes are accepted;
    // SQLite has no limit.
    public async Task LongNamesAsync()
    {
        await SetupAsync();
        var name63 = new string('k', 63);
        var name64 = new string('k', 64);
        var before = await SnapshotAsync();

        if (Postgres)
        {
            Assert.IsType<IdentifierTooLongException>(await RefusedAsync(b => b.AddCheckConstraint("cc_t", name64, ColumnPredicate.Always())));
            Assert.IsType<IdentifierTooLongException>(await RefusedAsync(b => b.AddCheckConstraint("cc_t", name64, ColumnPredicate.Always(), true)));
            Assert.IsType<IdentifierTooLongException>(await RefusedAsync(b => b.DropCheckConstraint("cc_t", name64)));
            Assert.IsType<IdentifierTooLongException>(await RefusedAsync(b => b.DropCheckConstraint("cc_t", name64, true)));
            Assert.IsType<IdentifierTooLongException>(await RefusedAsync(b => b.CreateTable("cc_long", t => t.Column("a", ColumnType.Int32).Check(name64, ColumnPredicate.Always()))));
            Assert.Equal(before, await SnapshotAsync());
        }
        await RunAsync(b => b.AddCheckConstraint("cc_t", name63, ColumnPredicate.GreaterOrEqual(C("a"), I(0))));
        Assert.Equal(new CatalogConstraint(name63, CatalogConstraintKind.Check), await ConstraintAsync("cc_t", name63));
        await RunAsync(b => b.DropCheckConstraint("cc_t", name63));
        Assert.Null(await ConstraintAsync("cc_t", name63));
        if (!Postgres)
        {
            await RunAsync(b => b.AddCheckConstraint("cc_t", name64, ColumnPredicate.GreaterOrEqual(C("a"), I(0))));
            Assert.NotNull(await ConstraintAsync("cc_t", name64));
        }
    }

    // ---- the predicate matrix (AC8) ----

    private static readonly string[] MatrixColumns = ["id", "name", "other", "rank", "price", "active", "at", "doc"];

    private static readonly object?[][] MatrixRows =
    [
        [1L, "Alpha", "alpha", 5, 9.50m, true, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), "{\"n\": 5, \"b\": true, \"s\": \"x\"}"],
        [2L, "beta", null, 10, 10.25m, false, new DateTime(2024, 6, 1, 0, 0, 0, DateTimeKind.Utc), "{\"n\": 20, \"b\": false, \"s\": \"y\"}"],
        [3L, null, "gamma", null, null, null, null, null],
        [4L, "it's", "it's", 0, 100.00m, true, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "{\"n\": 1, \"b\": true, \"s\": \"it's\"}"],
        [5L, "ÄÖ", "äö", 7, 0.50m, false, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), "{\"n\": 7, \"b\": false}"],
        [6L, "", "", 5, 10.00m, true, new DateTime(2024, 6, 1, 0, 0, 0, DateTimeKind.Utc), "{\"n\": \"x\", \"b\": \"maybe\"}"],
    ];

    // Each case: the predicate and the ids of the rows it is FALSE for (a row whose predicate is NULL passes a CHECK).
    private static IEnumerable<(string Label, ColumnPredicate Predicate, long[] Rejected)> MatrixCases()
    {
        yield return ("integer comparison", ColumnPredicate.GreaterOrEqual(C("rank"), I(5)), [4]);
        yield return ("decimal comparison", ColumnPredicate.Less(C("price"), ColumnValue.Decimal(10.1m)), [2, 4]);
        yield return ("timestamp comparison", ColumnPredicate.GreaterOrEqual(C("at"), ColumnValue.Timestamp(new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc))), [1, 5]);
        yield return ("text equality or integer equality", ColumnPredicate.Or(ColumnPredicate.Equal(C("name"), ColumnValue.Text("beta")), ColumnPredicate.Equal(C("rank"), I(5))), [4, 5]);
        yield return ("text in", ColumnPredicate.In(C("name"), ColumnValue.Text("Alpha"), ColumnValue.Text("beta")), [4, 5, 6]);
        yield return ("length", ColumnPredicate.Greater(ColumnValue.Length(C("name")), I(3)), [5, 6]);
        yield return ("lower over ASCII", ColumnPredicate.Equal(ColumnValue.Lower(C("name")), ColumnValue.Text("alpha")), [2, 4, 5, 6]);
        yield return ("is null", ColumnPredicate.IsNull(C("other")), [1, 3, 4, 5, 6]);
        yield return ("is not null", ColumnPredicate.IsNotNull(C("other")), [2]);
        yield return ("not", ColumnPredicate.Not(ColumnPredicate.Greater(C("rank"), I(6))), [2, 5]);
        yield return ("and", ColumnPredicate.And(ColumnPredicate.Greater(C("rank"), I(4)), ColumnPredicate.Less(C("price"), ColumnValue.Decimal(10m))), [2, 4, 6]);
        yield return ("coalesce over an integer", ColumnPredicate.Greater(ColumnValue.Coalesce(C("rank"), I(10)), I(4)), [4]);
        yield return ("coalesce over a decimal", ColumnPredicate.Greater(ColumnValue.Coalesce(C("price"), ColumnValue.Decimal(0m)), I(5)), [3, 5]);
        yield return ("json key in text order", ColumnPredicate.Equal(ColumnValue.JsonKeyValue("doc", new JsonKey("s")), ColumnValue.Text("x")), [2, 4]);
        yield return ("boolean", ColumnPredicate.Equal(C("active"), ColumnValue.Bool(true)), [2, 5]);
        yield return ("always", ColumnPredicate.Always(), []);
    }

    private void MatrixTable(MigrationBuilder b, string name, Action<TableBuilder>? extra = null) => b.CreateTable(name, t =>
    {
        t.Column("id", ColumnType.Int64, nullable: false, primaryKey: true)
            .Column("name", ColumnType.Text)
            .Column("other", ColumnType.Text)
            .Column("rank", ColumnType.Int32)
            .DecimalColumn("price", 12, 2)
            .Column("active", ColumnType.Bool)
            .Column("at", ColumnType.Timestamp)
            .JsonbColumn("doc");
        extra?.Invoke(t);
    });

    private Task InsertRowAsync(string table, object?[] row) =>
        MigrationRunner.ApplyAsync(source, provider, new MigrationBuilder(provider).InsertData(table, MatrixColumns, row).Nodes);

    private async Task<ConstraintViolationException?> InsertViolationAsync(string table, object?[] row)
    {
        var failure = await Record.ExceptionAsync(() => InsertRowAsync(table, row));
        if (failure is null) return null;
        for (var error = failure; error is not null; error = error.InnerException)
        {
            if (error is ConstraintViolationException classified) return classified;
            if (error is DbException driver && provider.ClassifyConstraintViolation(driver) is { } found) return found;
        }
        throw new Xunit.Sdk.XunitException("the insert failed, but not as a constraint violation: " + failure);
    }

    // I5: one scenario, the same expected accepted set on both engines: at create time every row is inserted one by one into a table made
    // with the check, and at add time a table holding only the accepted rows takes the check while a table holding one rejected row does
    // not and changes nothing.
    public async Task PredicateMatrixAsync()
    {
        var index = 0;
        foreach (var (label, predicate, rejected) in MatrixCases())
        {
            index++;
            var created = "pm_c" + index.ToString(CultureInfo.InvariantCulture);
            await RunAsync(b => MatrixTable(b, created, t => t.Check("ck_pm", predicate)));
            foreach (var row in MatrixRows)
            {
                var violation = await InsertViolationAsync(created, row);
                var id = (long)row[0]!;
                if (rejected.Contains(id))
                {
                    Assert.True(violation is not null, label + ": row " + id + " should be refused at create time");
                    Assert.Equal(ConstraintViolationKind.Check, violation!.Kind);
                }
                else Assert.True(violation is null, label + ": row " + id + " should be accepted at create time: " + violation);
            }
            Assert.Equal((long)(MatrixRows.Length - rejected.Length), await CountAsync("SELECT count(*) FROM " + created));

            var accepted = "pm_a" + index.ToString(CultureInfo.InvariantCulture);
            await RunAsync(b => MatrixTable(b, accepted));
            foreach (var row in MatrixRows.Where(r => !rejected.Contains((long)r[0]!))) await InsertRowAsync(accepted, row);
            await RunAsync(b => b.AddCheckConstraint(accepted, "ck_pm", predicate));
            Assert.Equal(new CatalogConstraint("ck_pm", CatalogConstraintKind.Check), await ConstraintAsync(accepted, "ck_pm"));
            Assert.Equal((long)(MatrixRows.Length - rejected.Length), await CountAsync("SELECT count(*) FROM " + accepted));

            foreach (var id in rejected)
            {
                var single = "pm_r" + index.ToString(CultureInfo.InvariantCulture) + "_" + id.ToString(CultureInfo.InvariantCulture);
                await RunAsync(b => MatrixTable(b, single));
                await InsertRowAsync(single, MatrixRows.Single(r => (long)r[0]! == id));
                await RefusedAsync(b => b.AddCheckConstraint(single, "ck_pm", predicate));
                Assert.Null(await ConstraintAsync(single, "ck_pm"));
                Assert.Equal(1L, await CountAsync("SELECT count(*) FROM " + single));
            }
        }
    }

    private static readonly string[] DecimalColumns = ["id", "d"];

    private static readonly (long Id, decimal Value)[] DecimalRows =
    [
        (1, -0.01m), (2, 0m), (3, 0.00m), (4, 0.01m), (5, 1.5m), (6, 1.50m), (7, 9.5m), (8, 10.25m), (9, 9999999999.99m),
    ];

    private static IEnumerable<(string Label, ColumnPredicate Predicate, long[] Accepted)> DecimalCases()
    {
        yield return (">= 0", ColumnPredicate.GreaterOrEqual(C("d"), ColumnValue.Decimal(0m)), [2, 3, 4, 5, 6, 7, 8, 9]);
        yield return ("<> 0", ColumnPredicate.NotEqual(C("d"), ColumnValue.Decimal(0m)), [1, 4, 5, 6, 7, 8, 9]);
        yield return ("in (1.50, 2)", ColumnPredicate.In(C("d"), ColumnValue.Decimal(1.50m), ColumnValue.Decimal(2m)), [5, 6]);
        yield return ("= 1.5", ColumnPredicate.Equal(C("d"), ColumnValue.Decimal(1.5m)), [5, 6]);
        yield return ("9.5 below 10.25", ColumnPredicate.Less(C("d"), ColumnValue.Decimal(10m)), [1, 2, 3, 4, 5, 6, 7]);
    }

    private Task InsertDecimalAsync(string table, (long Id, decimal Value) row) =>
        MigrationRunner.ApplyAsync(source, provider, new MigrationBuilder(provider).InsertData(table, DecimalColumns, [row.Id, row.Value]).Nodes);

    // I5: decimal(12,2) rows (negative, zero, scale variants, 9.5 against 10.25, the 12-digit boundary) accept and reject the same rows on
    // both engines, at insert time into a table made with the check and at add time over existing rows.
    public async Task DecimalParityAsync()
    {
        var index = 0;
        foreach (var (label, predicate, accepted) in DecimalCases())
        {
            index++;
            var created = "dp_c" + index.ToString(CultureInfo.InvariantCulture);
            await RunAsync(b => b.CreateTable(created, t => t
                .Column("id", ColumnType.Int64, nullable: false, primaryKey: true)
                .DecimalColumn("d", 12, 2)
                .Check("ck_dp", predicate)));
            foreach (var row in DecimalRows)
            {
                var failure = await Record.ExceptionAsync(() => InsertDecimalAsync(created, row));
                Assert.True(accepted.Contains(row.Id) == failure is null, label + ": row " + row.Id + " (" + row.Value.ToString(CultureInfo.InvariantCulture) + ") at create time: " + failure);
            }
            Assert.Equal((long)accepted.Length, await CountAsync("SELECT count(*) FROM " + created));

            foreach (var row in DecimalRows)
            {
                var single = "dp_a" + index.ToString(CultureInfo.InvariantCulture) + "_" + row.Id.ToString(CultureInfo.InvariantCulture);
                await RunAsync(b => b.CreateTable(single, t => t.Column("id", ColumnType.Int64, nullable: false, primaryKey: true).DecimalColumn("d", 12, 2)));
                await InsertDecimalAsync(single, row);
                var failure = await Record.ExceptionAsync(() => RunAsync(b => b.AddCheckConstraint(single, "ck_dp", predicate)));
                Assert.True(accepted.Contains(row.Id) == failure is null, label + ": row " + row.Id + " (" + row.Value.ToString(CultureInfo.InvariantCulture) + ") at add time: " + failure);
                Assert.Equal(accepted.Contains(row.Id), await ConstraintAsync(single, "ck_dp") is not null);
            }
        }
    }

    // I5: a JSON key read in Number order inside a CHECK is not refused; what each engine does is recorded here as observed.
    public async Task JsonNumberOrderAsync()
    {
        await RunAsync(b => MatrixTable(b, "pm_json", t => t.Check("ck_json", ColumnPredicate.GreaterOrEqual(ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number), ColumnValue.Decimal(5m)))));
        var outcome = new List<string>();
        foreach (var row in MatrixRows)
            outcome.Add((long)row[0]! + ":" + (await InsertViolationAsync("pm_json", row) is null ? "accepted" : "refused"));
        Assert.Equal(JsonNumberOutcome, string.Join(",", outcome));
    }

    // Observed on SQLite and on PostgreSQL alike: a number member compares as a number, a missing document and a member that is no number
    // make the predicate NULL, and a CHECK accepts NULL.
    private const string JsonNumberOutcome = "1:accepted,2:accepted,3:accepted,4:refused,5:accepted,6:accepted";

    private static Exception? Unwrap(Exception? failure)
    {
        for (var error = failure; error is not null; error = error.InnerException)
            if (error is DbException) return error;
        return failure;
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
