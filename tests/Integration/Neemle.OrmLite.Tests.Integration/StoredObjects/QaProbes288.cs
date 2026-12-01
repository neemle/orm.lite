using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

// QA scratch probes for ORML-288 (never for merge).
public sealed class QaProbes288
{
    private static CreateTable Table(string name) => new(name,
    [
        new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true),
        new ColumnDef("note", new TypeRef(ColumnType.Text)),
        new ColumnDef("deleted_at", new TypeRef(ColumnType.Timestamp)),
    ]);

    private static async Task<long> Count(Func<DbConnection> open, string sql)
    {
        await using var c = open(); await c.OpenAsync();
        await using var cmd = c.CreateCommand(); cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private static async Task Exec(Func<DbConnection> open, string sql)
    {
        await using var c = open(); await c.OpenAsync();
        await using var cmd = c.CreateCommand(); cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    [SkippableFact(DisplayName = "QA PG probes")]
    public async Task Postgres_probes()
    {
        await using var server = PostgresServer.Require();
        var db = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(db);
        var p = PostgresProvider.Instance;
        Func<DbConnection> open = () => new NpgsqlConnection(db);
        Task Apply(params Node[] ops) => MigrationRunner.ApplyAsync(source, p, ops);
        string fnBody = "LANGUAGE plpgsql AS $$ BEGIN RETURN NULL; END $$";

        // P1 missing table
        await Apply(new DropTrigger("nosuch", "tr"));
        var p1 = await Assert.ThrowsAsync<PostgresException>(() => Apply(new DropTrigger("nosuch", "tr", false)));
        Assert.Equal("42P01", p1.SqlState);

        // P2 same trigger name on two tables
        await Apply(Table("a"), Table("b"));
        await Exec(open, $"CREATE FUNCTION fn_shared() RETURNS trigger {fnBody}; CREATE TRIGGER tr AFTER INSERT ON a FOR EACH ROW EXECUTE FUNCTION fn_shared(); CREATE TRIGGER tr AFTER INSERT ON b FOR EACH ROW EXECUTE FUNCTION fn_shared();");
        await Apply(new DropTrigger("a", "tr"));
        Assert.Equal(1L, await Count(open, "SELECT count(*) FROM pg_trigger WHERE tgname='tr' AND NOT tgisinternal"));
        Assert.Equal(1L, await Count(open, "SELECT count(*) FROM pg_trigger WHERE tgname='tr' AND tgrelid='b'::regclass"));

        // P3 mixed case + quote + injection-looking names
        await Exec(open, "CREATE TABLE \"Mixed\" (id int); CREATE TABLE victim (id int)");
        await Exec(open, $"CREATE FUNCTION \"F\"\"x\"() RETURNS trigger {fnBody}; CREATE TRIGGER \"Tr\"\"X; DROP TABLE victim; --\" AFTER INSERT ON \"Mixed\" FOR EACH ROW EXECUTE FUNCTION \"F\"\"x\"()");
        await Apply(new DropTrigger("Mixed", "Tr\"X; DROP TABLE victim; --"), new DropFunction("F\"x"));
        Assert.Equal(0L, await Count(open, "SELECT count(*) FROM pg_trigger WHERE tgrelid='\"Mixed\"'::regclass AND NOT tgisinternal"));
        Assert.Equal(0L, await Count(open, "SELECT count(*) FROM pg_proc WHERE proname='F\"x'"));
        Assert.Equal(1L, await Count(open, "SELECT count(*) FROM pg_class WHERE relname='victim'"));

        // P5 long (70) names are cut by the server the same way on create and drop
        var longTrigger = "t" + new string('x', 69);
        var longFn = "f" + new string('y', 69);
        await Exec(open, $"CREATE FUNCTION \"{longFn}\"() RETURNS trigger {fnBody}; CREATE TRIGGER \"{longTrigger}\" AFTER INSERT ON a FOR EACH ROW EXECUTE FUNCTION \"{longFn}\"()");
        await Apply(new DropTrigger("a", longTrigger, false), new DropFunction(longFn, false));
        Assert.Equal(0L, await Count(open, $"SELECT count(*) FROM pg_proc WHERE proname LIKE 'fyyyy%'"));

        // P8 same unit: raw create then drops
        await Apply(
            new RawSql("postgres", $"CREATE FUNCTION fn_u() RETURNS trigger {fnBody}"),
            new RawSql("postgres", "CREATE TRIGGER tr_u AFTER INSERT ON a FOR EACH ROW EXECUTE FUNCTION fn_u()"),
            new DropTrigger("a", "tr_u", false), new DropFunction("fn_u", false));
        Assert.Equal(0L, await Count(open, "SELECT count(*) FROM pg_proc WHERE proname='fn_u'"));

        // P4 history installed; case-variant lookalikes
        await Apply(Table("orders"), Table("plain"));
        await Apply(RowHistoryDdl.Install([new RowHistoryTable("orders", "id", "deleted_at", "", [])]));
        await Exec(open, "CREATE TRIGGER \"ROW_HISTORY_U\" AFTER INSERT ON plain FOR EACH ROW EXECUTE FUNCTION fn_shared()");
        await Apply(new DropTrigger("plain", "ROW_HISTORY_U", false));
        Assert.Equal(0L, await Count(open, "SELECT count(*) FROM pg_trigger WHERE tgname='ROW_HISTORY_U'"));
        Assert.Equal(1L, await Count(open, "SELECT count(*) FROM pg_trigger WHERE tgname='row_history_u'"));
        var p4 = await Assert.ThrowsAsync<PostgresException>(() => Apply(new DropFunction("ROW_HISTORY_CAPTURE", false)));
        Assert.Equal("42883", p4.SqlState);
        Assert.Equal(1L, await Count(open, "SELECT count(*) FROM pg_proc WHERE proname='row_history_capture'"));

        // P6 two pending migrations: second holds an owned name inside a Script; first must not run
        var first = MigrationContribution.Of("0001_first", Reversibility.Irreversible, [Table("pending_a")]);
        var second = MigrationContribution.Of("0002_second", Reversibility.Irreversible, [new Script([new DropFunction("row_history_capture")])]);
        await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.RunAsync(source, p, [first, second]));
        Assert.Equal(0L, await Count(open, "SELECT count(*) FROM information_schema.tables WHERE table_name='pending_a'"));
        Assert.Equal(1L, await Count(open, "SELECT count(*) FROM pg_proc WHERE proname='row_history_capture'"));
        // P7 Script in Apply after a table
        await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => Apply(Table("late7"), new Script([new DropTrigger("orders", "row_history_d")])));
        Assert.Equal(0L, await Count(open, "SELECT count(*) FROM information_schema.tables WHERE table_name='late7'"));
    }

    [Fact(DisplayName = "QA SQLite probes")]
    public async Task Sqlite_probes()
    {
        using var files = new SqliteFiles();
        var opts = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("q.db") };
        var source = SqliteProviderFactory.Instance.CreateDataSource(opts, DbLaneKind.Request);
        var p = SqliteProviderFactory.Instance.CreateProvider(opts);
        Func<DbConnection> open = () => new SqliteConnection("Data Source=" + files.Path("q.db") + ";Pooling=False");
        Task Apply(params Node[] ops) => MigrationRunner.ApplyAsync(source, p, ops);
        Task<long> Trig(string n) => Count(open, $"SELECT count(*) FROM sqlite_schema WHERE type='trigger' AND name='{n}'");

        // S1 mixed case table and trigger
        await Apply(Table("Orders"), Table("Other"));
        await Exec(open, "CREATE TRIGGER Tr_Mixed AFTER INSERT ON Orders BEGIN SELECT 1; END");
        await Apply(new DropTrigger("orders", "tr_mixed", false));
        Assert.Equal(0L, await Trig("Tr_Mixed"));

        // S2 quote in the name
        await Exec(open, "CREATE TRIGGER \"tr\"\"x\" AFTER INSERT ON Orders BEGIN SELECT 1; END");
        Assert.Equal(1L, await Trig("tr\"x"));
        await Apply(new DropTrigger("Orders", "tr\"x", false));
        Assert.Equal(0L, await Trig("tr\"x"));

        // S5 same unit: raw create then drop
        await Apply(
            new RawSql("sqlite", "CREATE TRIGGER tr_same AFTER INSERT ON Orders BEGIN SELECT 1; END"),
            new DropTrigger("Orders", "tr_same", false));
        Assert.Equal(0L, await Trig("tr_same"));

        // S6 second drop in the unit fails and the unit rolls back
        await Exec(open, "CREATE TRIGGER tr_two AFTER INSERT ON Orders BEGIN SELECT 1; END");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Apply(Table("late6"), new DropTrigger("Orders", "tr_two", false), new DropTrigger("Orders", "tr_two", false)));
        Assert.Equal(1L, await Trig("tr_two"));
        Assert.Equal(0L, await Count(open, "SELECT count(*) FROM sqlite_schema WHERE name='late6'"));

        // S3 history on the table (history needs a plain lower-case name): owned variants refused, other-table statement reaches nothing
        await Apply(RowHistoryDdl.Install([new RowHistoryTable("orders", "id", "deleted_at", "", [])]));
        Assert.Equal(2L, await Count(open, "SELECT count(*) FROM sqlite_schema WHERE type='trigger' AND name LIKE 'orm_history_%'"));
        await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => Apply(new DropTrigger("ORDERS", "ORM_HISTORY_ORDERS_U", false)));
        await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => Apply(new DropTrigger("Orders", "orm_history_Orders_d")));
        await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => Apply(Table("late3"), new Script([new DropTrigger("orders", "orm_history_orders_u")])));
        Assert.Equal(0L, await Count(open, "SELECT count(*) FROM sqlite_schema WHERE name='late3'"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Apply(new DropTrigger("Other", "orm_history_orders_u", false)));
        await Apply(new DropTrigger("Other", "orm_history_orders_d"));
        Assert.Equal(2L, await Count(open, "SELECT count(*) FROM sqlite_schema WHERE type='trigger' AND name LIKE 'orm_history_%'"));
        await Exec(open, "INSERT INTO Orders (id, note) VALUES ('" + Guid.NewGuid() + "', 'a')");
        await Exec(open, "UPDATE Orders SET note = 'b'");
        Assert.Equal(1L, await Count(open, "SELECT count(*) FROM row_history"));

        // S4 two pending migrations, DropFunction in the second inside a Script: nothing of the first runs
        var first = MigrationContribution.Of("0001_first", Reversibility.Irreversible, [Table("pending_a")]);
        var second = MigrationContribution.Of("0002_second", Reversibility.Irreversible, [new Script([new DropFunction("f")])]);
        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.RunAsync(source, p, [first, second]));
        Assert.Equal(0L, await Count(open, "SELECT count(*) FROM sqlite_schema WHERE name='pending_a'"));
    }
}
