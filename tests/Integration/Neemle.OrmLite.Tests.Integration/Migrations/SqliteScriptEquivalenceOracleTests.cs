using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-386 (ADR a4b0ba86 v3, D-S): the sequential-equivalence oracle of the SQLite Script rule, independent of the
// footprint table. The property (G1): a Script that validation ACCEPTS leaves the database in the state its members leave
// when each runs as an operation of its own, which is how the runner plans and runs top-level operations; a Script that
// is refused, or that fails, leaves the database as it was. Every ordered pair of about 25 instances of the operations
// that a migration can hold is run once as a Script and once one by one, each on its own copy of one prepared database,
// and the two states (sqlite_schema, every row of every table, the markers) are compared.
public sealed class SqliteScriptEquivalenceOracleTests
{
    private static ColumnDef Text(string name, bool nullable = true) => new(name, new TypeRef(ColumnType.Text), nullable);

    private static ColumnRef C(string name) => new(name);

    private static Select Query(string table) => new([new IntLit(1)], new TableRef(table));

    private static NodeList Terms(params string[] names) => NodeList.Of(names.Select(n => (Node)C(n)));

    // Each instance is a factory because a node is built fresh for each of its runs.
    private static readonly (string Name, Func<Node> Make)[] Instances =
    [
        ("AddColumn native t.a", () => new AddColumn("t", Text("a"), false)),
        ("AddColumn native t.b", () => new AddColumn("t", Text("b"), false)),
        ("AddColumn rebuilding t.r", () => new AddColumn("t", Text("r", false) with { Default = new StringLit("x") }, false)),
        ("AddColumn native h.a", () => new AddColumn("h", Text("a"), false)),
        ("DropColumn t.n", () => new DropColumn("t", "n", false)),
        ("DropColumn h.c", () => new DropColumn("h", "c", false)),
        ("RenameColumn t.c", () => new RenameColumn("t", "c", "c2")),
        ("RenameColumn h.c", () => new RenameColumn("h", "c", "c2")),
        ("RenameColumn s.deleted_at", () => new RenameColumn("s", "deleted_at", "gone_at")),
        ("CreateTable w", () => new CreateTable("w", [Text("id", false) with { PrimaryKey = true }, Text("z")])),
        ("DropTable o", () => new DropTable("o")),
        ("DropTable s", () => new DropTable("s")),
        ("CreateIndex ix_n", () => new CreateIndex("ix_n", "t", Terms("n"))),
        ("CreateIndex ix_w on w", () => new CreateIndex("ix_w", "w", Terms("z"))),
        ("CreateIndex lowered", () => new CreateIndex("ix_l", "t", [new Call(Fn.Lower, [C("c")])])),
        ("DropIndex ix_c", () => new DropIndex("ix_c", false)),
        ("CreateView v2", () => new CreateView("v2", Query("t"), false)),
        ("DropView v_t", () => new DropView("v_t", false)),
        ("AddForeignKey t.c", () => new AddForeignKey(
            "fk_t", "t", [C("c")], "o", [C("id")], ReferentialAction.Cascade, ReferentialAction.NoAction)),
        ("AddConstraint t unique n", () => new AddConstraint("t", new UniqueDef("uq_n", [C("n")]))),
        ("InsertData t", () => new InsertData("t", Terms("id", "c"), [new DataRow([new StringLit("r9"), new StringLit("z")])])),
        ("UpdateData s soft", () => new UpdateData(
            "s", [new Assignment(C("deleted_at"), new StringLit("2026-01-01"))], new BoolLit(true))),
        ("SoftDeleteColumn t add", () => new SoftDeleteColumn("t", "v1", false)),
        ("SoftDeleteColumn s remove", () => new SoftDeleteColumn("s", "v1", true)),
        ("ConvertToLiveOnlyIndex u", () => new ConvertToLiveOnlyIndex(
            "u", Terms("c"), "deleted_at", "u_total", "u_live", true, "v1", false)),
        ("RowHistoryInstall x", () => RowHistoryDdl.Install([new RowHistoryTable("x", "id", "deleted_at", "", [])])),
        ("ReconcileIndex ix_r", () => new ReconcileIndex(new CreateIndex("ix_r", "t", Terms("c")), [C("c")])),
        ("DropTrigger h", () => new DropTrigger("h", "orm_history_h_i", true)),
    ];

    private static async Task<string> PrepareAsync()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync(
            "CREATE TABLE t(id TEXT PRIMARY KEY, c TEXT, n INTEGER);"
            + "INSERT INTO t VALUES ('r1', 'a', 1), ('r2', 'b', 2);"
            + "CREATE INDEX ix_c ON t(c);"
            + "CREATE VIEW v_t AS SELECT id FROM t;"
            + "CREATE TABLE o(id TEXT PRIMARY KEY);"
            + "CREATE TABLE s(id TEXT PRIMARY KEY, c TEXT);"
            + "CREATE TABLE u(id TEXT PRIMARY KEY, c TEXT, deleted_at TEXT);"
            + "CREATE UNIQUE INDEX u_total ON u(c);"
            + "CREATE TABLE h(id TEXT PRIMARY KEY, c TEXT, deleted_at TEXT);"
            + "CREATE TABLE x(id TEXT PRIMARY KEY, deleted_at TEXT);");
        var ds = scratch.Db.DataSource;
        await MigrationRunner.ApplyAsync(ds, scratch.Db.Provider, [new SoftDeleteColumn("s", "v1", false)]);
        await MigrationRunner.ApplyAsync(
            ds, scratch.Db.Provider, [RowHistoryDdl.Install([new RowHistoryTable("h", "id", "deleted_at", "", [])])]);
        var copy = Path.Combine(Directory.CreateTempSubdirectory("ormlite-oracle-").FullName, "base.db");
        await scratch.ExecuteAsync("PRAGMA wal_checkpoint(TRUNCATE)");
        await scratch.ExecuteAsync("VACUUM INTO '" + copy + "'");
        return copy;
    }

    private static async Task<string> StateAsync(string path)
    {
        await using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await connection.OpenAsync();
        var text = new System.Text.StringBuilder();
        var tables = new List<string>();
        await using (var schema = connection.CreateCommand())
        {
            schema.CommandText = "SELECT type, name, tbl_name, sql FROM sqlite_schema ORDER BY type, name";
            await using var reader = await schema.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                text.Append(reader.GetString(0)).Append('|').Append(reader.GetString(1)).Append('|')
                    .Append(reader.GetString(2)).Append('|').Append(reader.IsDBNull(3) ? "" : reader.GetString(3)).Append('\n');
                if (reader.GetString(0) == "table" && !reader.GetString(1).StartsWith("sqlite_", StringComparison.Ordinal))
                    tables.Add(reader.GetString(1));
            }
        }
        foreach (var table in tables)
        {
            await using var rows = connection.CreateCommand();
            rows.CommandText = "SELECT * FROM \"" + table + "\"";
            await using var reader = await rows.ExecuteReaderAsync();
            var lines = new List<string>();
            while (await reader.ReadAsync())
                lines.Add(string.Join(",", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "~" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
            lines.Sort(StringComparer.Ordinal);
            text.Append(table).Append(':').Append(string.Join(";", lines)).Append('\n');
        }
        return text.ToString();
    }

    private static async Task<(string Path, OrmContext Db)> CopyAsync(string source)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("ormlite-oracle-").FullName, "it.db");
        File.Copy(source, path);
        SqliteProviderFactory.Register();
        var db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = path, Pooling = false });
        return (path, db);
    }

    private static async Task<(string State, Exception? Error)> RunAsync(string source, Func<Node[]> operations)
    {
        var (path, db) = await CopyAsync(source);
        await using (db)
        {
            Exception? error = null;
            try
            {
                await MigrationRunner.ApplyAsync(db.DataSource, db.Provider, operations());
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException or System.Data.Common.DbException)
            {
                error = e;
            }
            return (await StateAsync(path), error);
        }
    }

    [Fact(DisplayName = "a Script that validation accepts leaves the state its members leave when each runs on its own; a "
        + "Script that is refused or fails leaves the database as it was; the pinned controls are accepted")]
    public async Task An_accepted_script_equals_the_sequential_run()
    {
        var baseDb = await PrepareAsync();
        var untouched = (await RunAsync(baseDb, () => [])).State;
        var divergences = new List<string>();
        var accepted = new HashSet<string>();
        foreach (var (firstName, first) in Instances)
            foreach (var (secondName, second) in Instances)
            {
                var pair = firstName + " , " + secondName;
                var script = await RunAsync(baseDb, () => [new Script(NodeList.Of([first(), second()]))]);
                var sequential = await RunAsync(baseDb, () => [first(), second()]);
                if (script.Error is not null)
                {
                    if (script.State != untouched) divergences.Add(pair + ": a refused or failed Script changed the database");
                    continue;
                }
                accepted.Add(pair);
                if (sequential.Error is not null)
                    divergences.Add(pair + ": the Script applied where the sequential run failed: " + sequential.Error.Message[..Math.Min(80, sequential.Error.Message.Length)]);
                else if (script.State != sequential.State)
                    divergences.Add(pair + ": the Script left another state than the sequential run");
            }

        Assert.Empty(divergences);
        foreach (var control in new[]
        {
            "CreateTable w , CreateIndex ix_w on w", "CreateTable w , InsertData t", "AddColumn native t.a , UpdateData s soft",
            "DropIndex ix_c , CreateIndex ix_n", "DropView v_t , CreateView v2",
        })
            Assert.Contains(control, accepted);
    }
}
