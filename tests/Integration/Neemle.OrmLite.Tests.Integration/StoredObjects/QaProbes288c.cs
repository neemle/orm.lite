using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

// QA scratch probe: an attached database must never be reached by DropTrigger. Never for merge.
public sealed class QaProbes288c
{
    private sealed class AttachSource(string main, string aux) : DbDataSource
    {
        public override string ConnectionString => "Data Source=" + main + ";Pooling=False";

        protected override DbConnection CreateDbConnection()
        {
            var c = new SqliteConnection(ConnectionString);
            c.StateChange += (_, e) =>
            {
                if (e.CurrentState != ConnectionState.Open) return;
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"ATTACH DATABASE '{aux}' AS aux";
                cmd.ExecuteNonQuery();
            };
            return c;
        }
    }

    private static long Scalar(string path, string sql, string? attach = null)
    {
        using var c = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        if (attach is not null) { cmd.CommandText = $"ATTACH DATABASE '{attach}' AS aux"; cmd.ExecuteNonQuery(); }
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static void Exec(string path, string sql)
    {
        using var c = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task Attached_schema_is_never_reached()
    {
        using var f = new SqliteFiles();
        var main = f.Path("main.db");
        var aux = f.Path("aux.db");
        Exec(aux, "CREATE TABLE a (id int); CREATE TRIGGER tr_x AFTER INSERT ON a BEGIN SELECT 1; END; CREATE TRIGGER tr_y AFTER INSERT ON a BEGIN SELECT 1; END;");
        Exec(main, "CREATE TABLE a (id int); CREATE TRIGGER tr_x AFTER INSERT ON a BEGIN SELECT 1; END;");
        var provider = SqliteProviderFactory.Instance.CreateProvider(new OrmLiteOptions { Provider = "sqlite", Path = main });
        var source = new AttachSource(main, aux);

        // Same name in main and aux: only main's goes.
        await MigrationRunner.ApplyAsync(source, provider, new Node[] { new DropTrigger("a", "tr_x", false) });
        Assert.Equal(0L, Scalar(main, "SELECT count(*) FROM main.sqlite_schema WHERE type='trigger' AND name='tr_x'"));
        Assert.Equal(1L, Scalar(main, "SELECT count(*) FROM aux.sqlite_schema WHERE type='trigger' AND name='tr_x'", aux));

        // Only aux has tr_y: no-op with ifExists, failure without; aux's stays.
        await MigrationRunner.ApplyAsync(source, provider, new Node[] { new DropTrigger("a", "tr_y") });
        await Assert.ThrowsAsync<InvalidOperationException>(() => MigrationRunner.ApplyAsync(source, provider, new Node[] { new DropTrigger("a", "tr_y", false) }));
        Assert.Equal(1L, Scalar(main, "SELECT count(*) FROM aux.sqlite_schema WHERE type='trigger' AND name='tr_y'", aux));
    }
}
