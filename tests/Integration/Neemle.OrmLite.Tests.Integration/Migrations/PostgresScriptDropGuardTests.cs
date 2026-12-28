using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresScriptDropGuardTests
{
    private static readonly string Full = "sg_" + new string('a', 60);

    private static readonly string Shorter = "sg_" + new string('a', 59);

    private static readonly ColumnRef Id = new("id");

    private static readonly ColumnRef Pid = new("pid");

    private static readonly TypeRef Int = new(ColumnType.Int32);

    private static UniqueDef Unique => new("sg_uq", [Id]);

    private static DropForeignKey Drop => new("sg_fk", "sg_child");

    private static RawSql Sql(string text) => new("postgres", text);

    private static readonly string[] Fixture =
    [
        "CREATE TABLE sg_parent (id integer PRIMARY KEY)",
        "INSERT INTO sg_parent (id) VALUES (7)",
        "CREATE TABLE sg_child (id integer, pid integer, spare integer, b integer, CONSTRAINT sg_fk FOREIGN KEY (pid) REFERENCES sg_parent (id), "
            + "CONSTRAINT sg_first FOREIGN KEY (id) REFERENCES sg_parent (id), CONSTRAINT sg_kept_ck CHECK (id > 0))",
        "CREATE TABLE sg_other (id integer NOT NULL, code text, n integer)",
        "CREATE TABLE sg_gone (id integer)",
        "CREATE TABLE sg_rename (id integer)",
        "CREATE INDEX sg_old_ix ON sg_other (code)",
        "CREATE VIEW sg_old_view AS SELECT 1 AS one",
        "CREATE SEQUENCE sg_old_seq",
        "CREATE FUNCTION sg_dropme() RETURNS integer LANGUAGE sql AS 'SELECT 1'",
        "CREATE FUNCTION sg_on_write() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NEW; END'",
        "CREATE TRIGGER sg_trg BEFORE INSERT ON sg_other FOR EACH ROW EXECUTE FUNCTION sg_on_write()",
        "CREATE TABLE " + Full + " (pid integer, CONSTRAINT sg_long_fk FOREIGN KEY (pid) REFERENCES sg_parent (id))",
        "CREATE TABLE " + Shorter + " (pid integer, CONSTRAINT sg_short_fk FOREIGN KEY (pid) REFERENCES sg_parent (id))",
        "CREATE TABLE " + Shorter + "b (id integer)",
    ];

    private const string Schema =
        "SELECT (SELECT string_agg(c.relname || ':' || c.relkind::text || ':' || coalesce(k.conname, ''), ',' ORDER BY c.relname, k.conname) "
        + "FROM pg_class c LEFT JOIN pg_constraint k ON k.conrelid = c.oid AND k.contype <> 'n' "
        + "WHERE c.relnamespace = 'public'::regnamespace AND c.relname LIKE 'sg%') || ';' || "
        + "(SELECT string_agg(table_name || '.' || column_name, ',' ORDER BY table_name, column_name) "
        + "FROM information_schema.columns WHERE table_schema = 'public' AND table_name LIKE 'sg%')";

    private static async Task Run(Func<NpgsqlDataSource, string, Task> body)
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, Fixture.Select(Sql).ToArray<Node>());
        await body(source, database);
    }

    private static async Task<string?> Read(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        return Convert.ToString(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Task<string?> Keys(NpgsqlDataSource source, string table) =>
        Read(source, "SELECT coalesce(string_agg(conname, ',' ORDER BY conname), '') FROM pg_constraint WHERE contype = 'f' AND conrelid = '" + table + "'::regclass");

    private static MigrationContribution Version(string name, Node operation) =>
        MigrationContribution.Of(name, Reversibility.Irreversible, [operation]);

    [SkippableFact(DisplayName = "ORML-507 PostgreSQL: a drop after a Script member that can give its table a constraint is refused before any pending migration runs, and the schema is kept")]
    public Task Drop_after_a_constraint_source_is_refused_before_any_statement() => Run(async (source, _) =>
    {
        var cases = new (string Source, Node Member, DropForeignKey Drop)[]
        {
            ("AddConstraint", new AddConstraint("sg_child", Unique), Drop),
            ("AddConstraint", new AddConstraint("sg_child", new CheckDef("sg_ck", new Compare(CompareOp.Greater, Id, new IntLit(0)))), Drop),
            ("CreateTable", new CreateTable("sg_made", [new ColumnDef("id", Int)], [Unique]), new DropForeignKey("sg_uq", "sg_made") { IfExists = true }),
            ("AddColumn", new AddColumn("sg_child", new ColumnDef("extra", Int)), Drop),
            ("RenameTable", new RenameTable("sg_other", "sg_renamed_other"), new DropForeignKey("sg_fk", "sg_renamed_other") { IfExists = true }),
            ("RawSql", Sql("ALTER TABLE sg_child ADD CONSTRAINT sg_raw UNIQUE (id)"), new DropForeignKey("sg_raw", "sg_child") { IfExists = true }),
            ("PgDataLiteral", new PgDataLiteral("ALTER TABLE sg_child ADD CONSTRAINT sg_raw UNIQUE (id)"), new DropForeignKey("sg_raw", "sg_child") { IfExists = true }),
            ("AddConstraint", new AddConstraint(Full + "_old", Unique), new DropForeignKey("sg_long_fk", Full)),
            ("AddConstraint", new AddConstraint(Shorter + "\u00e9", Unique), new DropForeignKey("sg_short_fk", Shorter)),
        };
        var before = await Read(source, Schema);

        foreach (var (name, member, drop) in cases)
        {
            var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => MigrationRunner.RunAsync(
                source,
                PostgresProvider.Instance,
                [Version("9001_early", Sql("CREATE TABLE sg_early (id integer)")), Version("9002_refused", new Script([member, drop]))]));

            Assert.Contains($"constraint '{drop.Constraint}' of table '{drop.Table}'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains($"after {name}, ", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("nothing was executed", refusal.Message, StringComparison.Ordinal);
            Assert.Equal(before, await Read(source, Schema));
        }
    });

    [SkippableFact(DisplayName = "ORML-507 PostgreSQL: an earlier member of another nested Script refuses the drop")]
    public Task Nested_scripts_are_followed_in_order() => Run(async (source, _) =>
    {
        var before = await Read(source, Schema);
        var script = new Script([new Script([new AddConstraint("sg_child", Unique)]), new Script([new Script([Drop])])]);

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [script]));

        Assert.Contains("after AddConstraint, ", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(before, await Read(source, Schema));
    });

    [SkippableFact(DisplayName = "ORML-507 PostgreSQL: the unit refuses the drop by itself, before the Script's first statement, and plans a drop that comes first")]
    public Task Unit_refuses_without_the_planner_validation() => Run(async (source, database) =>
    {
        var refused = new Script([new AddConstraint("sg_child", Unique), Drop]);
        var planned = new Script([Drop, new AddConstraint("sg_child", Unique)]);
        var before = await Read(source, Schema);
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var unit = await PostgresProvider.Instance.Planner!.BeginUnitAsync(connection, [refused, planned], CancellationToken.None);

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => unit.PlanAsync(refused, transaction, CancellationToken.None));
        var statements = await unit.PlanAsync(planned, transaction, CancellationToken.None);

        Assert.Contains("after AddConstraint, ", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(2, statements.Count);
        Assert.Equal("ALTER TABLE \"sg_child\" DROP CONSTRAINT \"sg_fk\"", statements[0].Text);
        await transaction.RollbackAsync();
        Assert.Equal(before, await Read(source, Schema));
    });

    [SkippableFact(DisplayName = "ORML-507 PostgreSQL: members that cannot give the dropped key's table a constraint run, and the foreign key is dropped")]
    public Task Members_that_cannot_add_a_constraint_run_with_the_drop() => Run(async (source, _) =>
    {
        var script = new Script([
            new CreateTable("sg_made", [new ColumnDef("id", Int)], [new UniqueDef("sg_made_uq", [Id])]),
            new AddColumn("sg_other", new ColumnDef("added", Int)),
            new AddConstraint("sg_other", new UniqueDef("sg_other_uq", [Id])),
            new RenameTable("sg_rename", "sg_renamed"),
            new DropTable("sg_gone"),
            new DropColumn("sg_child", "b"),
            new DropConstraint("sg_child", "sg_kept_ck", true),
            new DropForeignKey("sg_first", "sg_child"),
            new DropIndex("sg_old_ix"),
            new DropView("sg_old_view"),
            new DropTrigger("sg_other", "sg_trg"),
            new DropFunction("sg_dropme"),
            new DropSequence("sg_old_seq"),
            new RenameColumn("sg_child", "spare", "moved"),
            new AddForeignKey("sg_added_fk", "sg_child", [new ColumnRef("moved")], "sg_parent", [Id]),
            new CreateIndex("sg_new_ix", "sg_child", [Pid]),
            new ConvertForeignKeyAction("sg_child", "sg_first", [Id], "sg_parent", [Id], ReferentialAction.Cascade, ReferentialAction.NoAction, ReferentialAction.NoAction),
            new SoftDeleteColumn("sg_other", "v1", false),
            new ConvertToLiveOnlyIndex("sg_other", [new ColumnRef("code")], "deleted_at", "sg_total_ix", "sg_live_ix", false, "v1", false),
            new SetComment("sg_other", null, "noted"),
            new CreateSequence("sg_seq"),
            new SessionLock(SessionLockOp.Wait, new IntLit(507)),
            new SessionLock(SessionLockOp.Release, new IntLit(507)),
            new InsertData("sg_other", [Id], [new DataRow([new IntLit(1)])]),
            new InsertSelect("sg_other", [Id], new Select([new ColumnRef("id", new AliasRef("s"))], new TableRef("sg_parent", "s"))),
            new UpdateData("sg_other", [new Assignment(new ColumnRef("n"), new IntLit(5))], new BoolLit(true)),
            new DeleteData("sg_other", "id", [new IntLit(1)]),
            new DeleteDataWhere("sg_other", new BoolLit(false)),
            new NextValue("sg_seq", 1),
            Drop,
        ]);

        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [script]);

        Assert.Equal("sg_added_fk", await Keys(source, "sg_child"));
        Assert.Equal("7:5", await Read(source, "SELECT string_agg(id || ':' || n, ',') FROM sg_other"));
        Assert.Equal("1", await Read(source, "SELECT last_value FROM sg_seq"));
        Assert.Equal(
            "sg_live_ix,sg_made,sg_new_ix,sg_renamed",
            await Read(source, "SELECT string_agg(relname, ',' ORDER BY relname) FROM pg_class WHERE relname IN "
                + "('sg_made', 'sg_renamed', 'sg_rename', 'sg_gone', 'sg_old_ix', 'sg_new_ix', 'sg_live_ix', 'sg_old_view', 'sg_old_seq')"));
        Assert.Equal("noted", await Read(source, "SELECT obj_description('sg_other'::regclass, 'pg_class')"));
    });

    [SkippableTheory(DisplayName = "ORML-507 PostgreSQL: a member the guard accepts but a Script cannot carry is refused for that reason, not as a constraint source, and the key is kept")]
    [InlineData("CreateView")]
    [InlineData("ReconcileIndex")]
    [InlineData("ReconcileIndexes")]
    public Task Members_a_script_cannot_carry_are_not_constraint_sources(string name) => Run(async (source, _) =>
    {
        var reconcile = new ReconcileIndex(new CreateIndex("sg_new_ix", "sg_child", [Pid]), [Pid]);
        Node member = name switch
        {
            "CreateView" => new CreateView("sg_view", new Select([new IntLit(1)], new TableRef("sg_child"))),
            "ReconcileIndex" => reconcile,
            _ => new ReconcileIndexes([reconcile]),
        };
        var before = await Read(source, Schema);

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() =>
            MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [new Script([member, Drop])]));

        Assert.Contains("reaches PostgresSerializer only after the provider has lowered it", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(before, await Read(source, Schema));
    });

    [SkippableFact(DisplayName = "ORML-507 PostgreSQL: a name the server keeps apart from the dropped key's table, and a constraint added after the drop or by its own operation, do not refuse the drop")]
    public Task Other_tables_and_later_adds_run_with_the_drop() => Run(async (source, _) =>
    {
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [new Script([new AddConstraint(Shorter + "b", new UniqueDef("sg_b_uq", [Id])), new DropForeignKey("sg_short_fk", Shorter)])]);
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [new Script([Drop, new AddConstraint("sg_child", Unique)])]);
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [new AddConstraint(Full, new UniqueDef("sg_full_uq", [Pid])), new DropForeignKey("sg_long_fk", Full)]);

        Assert.Equal("", await Keys(source, Shorter));
        Assert.Equal("sg_first", await Keys(source, "sg_child"));
        Assert.Equal("", await Keys(source, Full));
        Assert.Equal(
            "sg_b_uq,sg_full_uq,sg_uq",
            await Read(source, "SELECT string_agg(conname, ',' ORDER BY conname) FROM pg_constraint WHERE contype = 'u' AND conname LIKE 'sg%'"));
    });

    [SkippableTheory(DisplayName = "ORML-644 PostgreSQL: a DropForeignKey placed by hand in a PgBlock is not kind-checked and drops the unique constraint of that name")]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_drop_inside_a_block_is_not_kind_checked(bool conditional) => Run(async (source, _) =>
    {
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [new AddConstraint("sg_child", Unique)]);
        Node drop = new DropForeignKey("sg_uq", "sg_child");
        Node body = conditional ? new PgIf(new BoolLit(true), [drop], NodeList.Empty) : drop;

        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [new PgBlock("t", NodeList.Empty, [body])]);

        Assert.Equal("0", await Read(source, "SELECT count(*) FROM pg_constraint WHERE conname = 'sg_uq'"));
    });

    [SkippableFact(DisplayName = "ORML-644 PostgreSQL: a PgIf outside a PgBlock is a server syntax error, and the unique constraint is kept")]
    public Task A_drop_inside_a_bare_condition_cannot_run() => Run(async (source, _) =>
    {
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [new AddConstraint("sg_child", Unique)]);
        var before = await Read(source, Schema);
        var bare = new PgIf(new BoolLit(true), [new DropForeignKey("sg_uq", "sg_child")], NodeList.Empty);

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [bare]));

        Assert.Equal(PostgresErrorCodes.SyntaxError, error.SqlState);
        Assert.Equal(before, await Read(source, Schema));
    });
}
