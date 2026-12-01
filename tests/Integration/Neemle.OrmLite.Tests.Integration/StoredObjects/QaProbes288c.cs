using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

// QA scratch probe: an attached database must never be reached by DropTrigger. Never for merge.
public sealed class QaProbes288c
{
    private static void Exec(string path, string sql)
    {
        using var c = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long Scalar(string path, string aux, string sql)
    {
        using var c = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"ATTACH DATABASE '{aux}' AS aux";
        cmd.ExecuteNonQuery();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    [Fact]
    public async Task Attached_schema_is_never_reached()
    {
        using var f = new SqliteFiles();
        var main = f.Path("main.db");
        var aux = f.Path("aux.db");
        Exec(aux, "CREATE TABLE a (id int); CREATE TRIGGER tr_x AFTER INSERT ON a BEGIN SELECT 1; END; CREATE TRIGGER tr_y AFTER INSERT ON a BEGIN SELECT 1; END;");
        Exec(main, "CREATE TABLE a (id int); CREATE TRIGGER tr_x AFTER INSERT ON a BEGIN SELECT 1; END;");
        var options = new OrmLiteOptions { Provider = "sqlite", Path = main };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        // ATTACH outside any transaction on a connection of the library's own source; the source keeps the physical connection.
        await using (var c = await source.OpenConnectionAsync())
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = $"ATTACH DATABASE '{aux}' AS aux";
            await cmd.ExecuteNonQueryAsync();
        }
        RawSql Raw(string sql) => new("sqlite", sql);
        const string Seen = "CREATE TABLE IF NOT EXISTS probe_att AS SELECT (SELECT count(*) FROM aux.sqlite_schema WHERE type='trigger') AS aux_triggers";

        // Same name in main and aux: only main's goes (and the unit proves aux is attached on its connection).
        await MigrationRunner.ApplyAsync(source, provider, new Node[] { Raw(Seen), new DropTrigger("a", "tr_x", false) });
        Assert.Equal(2L, Scalar(main, aux, "SELECT aux_triggers FROM main.probe_att"));
        Assert.Equal(0L, Scalar(main, aux, "SELECT count(*) FROM main.sqlite_schema WHERE type='trigger' AND name='tr_x'"));
        Assert.Equal(1L, Scalar(main, aux, "SELECT count(*) FROM aux.sqlite_schema WHERE type='trigger' AND name='tr_x'"));

        // Only aux has tr_y: no-op with ifExists, failure without; aux's stays.
        await MigrationRunner.ApplyAsync(source, provider, new Node[] { new DropTrigger("a", "tr_y") });
        await Assert.ThrowsAsync<InvalidOperationException>(() => MigrationRunner.ApplyAsync(source, provider, new Node[] { new DropTrigger("a", "tr_y", false) }));
        Assert.Equal(1L, Scalar(main, aux, "SELECT count(*) FROM aux.sqlite_schema WHERE type='trigger' AND name='tr_y'"));
    }
}
