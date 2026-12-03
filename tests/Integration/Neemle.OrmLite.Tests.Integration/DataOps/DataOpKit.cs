using System.Collections.Concurrent;
using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.DataOps;

// ORML-284 on a real engine: one fresh database of the engine a test names (a SQLite file, or a new PostgreSQL database on the
// server ORMLITE_TEST_POSTGRES names; a PostgreSQL test skips without one), the library's own context over it that reports
// every statement to a sink, and the helpers the scenarios share. The tables are made and filled by the migration runner; what
// a test reads is read back through the typed statement executor (a Select over ColumnRef) or by the independent driver oracle
// of Scratch, never by the op under test.
// Records every statement and transaction event of one context.
internal sealed class DataOpSink : IOrmDiagnosticsSink
{
    private readonly ConcurrentQueue<StatementEvent> _statements = new();
    private readonly ConcurrentQueue<TransactionEvent> _transactions = new();

    public IReadOnlyList<StatementEvent> Statements => [.. _statements];

    public IReadOnlyList<TransactionEvent> Transactions => [.. _transactions];

    public void OnStatement(StatementEvent statement) => _statements.Enqueue(statement);

    public void OnTransaction(TransactionEvent transaction) => _transactions.Enqueue(transaction);
}

internal sealed class DataOpDb : IAsyncDisposable
{
    private DataOpDb(Scratch scratch, OrmContext db, DataOpSink sink)
    {
        Scratch = scratch;
        Db = db;
        Sink = sink;
    }

    public Scratch Scratch { get; }

    public OrmContext Db { get; }

    public DataOpSink Sink { get; }

    public string Engine => Scratch.Provider;

    public bool Postgres => Engine == "postgres";

    public static async Task<DataOpDb> OpenAsync(string engine)
    {
        var scratch = await Scratch.OpenAsync(engine, widenSqlite: true);
        var sink = new DataOpSink();
        var options = engine == "sqlite"
            ? new OrmLiteOptions { Provider = "sqlite", Path = scratch.SqlitePath, Pooling = false }
            : new OrmLiteOptions { Provider = "postgres", ConnectionString = scratch.PostgresConnection };
        options.Diagnostics.Sink = sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Information;
        options.Diagnostics.TransactionLevel = OrmLogLevel.Information;
        return new DataOpDb(scratch, await IntegrationAdmission.OpenAsync(options), sink);
    }

    public ValueTask DisposeAsync()
    {
        Npgsql.NpgsqlConnection.ClearAllPools();
        return Scratch.DisposeAsync();
    }

    // The operations in ONE unit with no history row, the way a host runs a set of operations.
    public Task ApplyAsync(params Node[] operations) => MigrationRunner.ApplyAsync(Db.DataSource, Db.Provider, operations);

    public Task ApplyAsync(Action<MigrationBuilder> build)
    {
        var builder = new MigrationBuilder(Db.Provider);
        build(builder);
        return MigrationRunner.ApplyAsync(Db.DataSource, Db.Provider, builder.Nodes);
    }

    // A migration of its own version: its history row is written in the unit that runs it.
    public Task RunAsync(string version, Action<MigrationBuilder> build, Action<MigrationBuilder>? down = null)
    {
        var builder = new MigrationBuilder(Db.Provider);
        build(builder);
        return MigrationRunner.RunAsync(
            Db.DataSource, Db.Provider,
            [MigrationContribution.Of(version, down is null ? Reversibility.Irreversible : Reversibility.Reversible, builder.Nodes, down)]);
    }

    public Task RevertAsync(string version, IReadOnlyList<Node> up, Action<MigrationBuilder>? down) =>
        MigrationRunner.RevertAsync(Db.DataSource, Db.Provider, MigrationContribution.Of(version, Reversibility.Reversible, up, down));

    // The statement events of the data ops, in the order they ran.
    public List<StatementEvent> Ops(string verb) => Sink.Statements
        .Where(s => s.Kind == StatementKind.Ddl && s.Text.StartsWith(verb + " ", StringComparison.Ordinal))
        .ToList();

    public async Task<long> CountAsync(string table) =>
        long.Parse((await Scratch.ScalarAsync("SELECT count(*) FROM " + table))!, CultureInfo.InvariantCulture);

    public async Task<bool> VersionRecordedAsync(string version) =>
        long.Parse((await Scratch.ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '" + version + "'"))!, CultureInfo.InvariantCulture) == 1;

    // Every row of a table as one text per id, over the named columns: two snapshots equal means the data is what it was.
    public async Task<SortedDictionary<long, string>> SnapshotAsync(string table, params string[] columns)
    {
        var select = new Select(
            [new ColumnRef("id"), .. columns.Select(c => (Node)new ColumnRef(c))],
            new TableRef(table),
            OrderBy: new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
        var rows = await Db.RowsAsync(select, r =>
        {
            var parts = new List<string>();
            for (var i = 1; i < r.FieldCount; i++)
                parts.Add(r.IsDBNull(i) ? "~" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture) ?? "?");
            return (Id: r.GetInt64(0), Text: string.Join("|", parts));
        });
        return new SortedDictionary<long, string>(rows.ToDictionary(r => r.Id, r => r.Text));
    }

    // The ids of the rows a predicate selects, the way the typed executor reads them.
    public async Task<long[]> IdsAsync(string table, ColumnPredicate where)
    {
        var select = new Select(
            [new ColumnRef("id")],
            new TableRef(table),
            new Where(NodeList.Of([where.ToNode()])),
            new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
        return (await Db.RowsAsync(select, r => r.GetInt64(0))).ToArray();
    }

    // The ids whose snapshot differs between two snapshots (a row that is gone counts as changed).
    public static long[] Changed(SortedDictionary<long, string> before, SortedDictionary<long, string> after) =>
        before.Keys.Where(id => !after.TryGetValue(id, out var now) || now != before[id]).ToArray();
}

internal static class Dop
{
    public static ColumnValue C(string name) => ColumnValue.Column(name);

    public static ColumnValue T(string text) => ColumnValue.Text(text);

    public static ColumnValue I(long number) => ColumnValue.Integer(number);

    public static ColumnAssignment Set(string column, ColumnValue value) => ColumnAssignment.Set(column, value);

    public static long[] Ids(params long[] ids) => ids;

    public static ColumnPredicate IdIs(long id) => ColumnPredicate.Equal(C("id"), I(id));
}
