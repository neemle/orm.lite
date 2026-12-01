// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header.
using System.Data.Common;
using System.Text.Encodings.Web;
using System.Text.Json;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// Round two, Security (A), real PostgreSQL: every attack key is one literal on the plain path and on the reconcile path, where the
// key is nested in a DO block and an EXECUTE. Each key adds one index; the read the query layer's serializer writes for the same
// key plans through it and finds the one document member it names.
public sealed class RoundTwoPostgresKeyLiteralTests
{
    private const string IndexCount = "SELECT count(*) FROM pg_indexes WHERE schemaname = 'public'";

    [SkippableFact(DisplayName = "every attack key is one literal on PostgreSQL, on the plain path and on the reconcile DO path, planned by the same key's read")]
    public async Task Every_attack_key_is_one_literal_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        var provider = PostgresProvider.Instance;
        var keys = RoundTwoAttackKeys.Keys;

        await MigrationRunner.ApplyAsync(source, provider,
            new MigrationBuilder(provider).CreateTable("docs", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("doc", ColumnType.Json)).Nodes);
        var document = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < keys.Length; i++) document[keys[i]] = "v" + i;
        var json = JsonSerializer.Serialize(document, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        await ExecuteAsync(source, "INSERT INTO docs (id, doc) VALUES (1, " + RoundTwoAttackKeys.Literal(json) + ")");

        for (var i = 0; i < keys.Length; i++)
        {
            var name = "ix_pa_" + i;
            var before = await CountAsync(source, IndexCount);
            await MigrationRunner.ApplyAsync(source, provider,
                new MigrationBuilder(provider).CreateIndex(name, "docs", IndexTerm.JsonKeyOf("doc", keys[i])).Nodes);
            await AssertOneNewIndexAsync(source, before, name, keys[i], i);
        }

        for (var i = 0; i < keys.Length; i++)
        {
            var name = "ix_pr_" + i;
            var before = await CountAsync(source, IndexCount);
            await MigrationRunner.ApplyAsync(source, provider, [Reconcile(name, keys[i])]);
            await AssertOneNewIndexAsync(source, before, name, keys[i], i);
        }
    }

    private static async Task AssertOneNewIndexAsync(DbDataSource source, long before, string name, string key, int i)
    {
        Assert.Equal(before + 1, await CountAsync(source, IndexCount));
        Assert.Equal(1L, await CountAsync(source, "SELECT count(*) FROM pg_indexes WHERE indexname = '" + name + "'"));

        var read = PostgresProvider.Instance.CreateSerializer()
            .Serialize(new JsonKeyText(new ColumnRef("doc"), new StringLit(key))).Text;
        var where = read + " = 'v" + i + "'";
        Assert.Contains(name + " ", await PlanAsync(source, "SELECT id FROM docs WHERE " + where));
        Assert.Equal(1L, await CountAsync(source, "SELECT count(*) FROM docs WHERE " + where));
    }

    private static ReconcileIndexes Reconcile(string name, string key) => new([new ReconcileIndex(
        new CreateIndex(name, "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", key).ToNode()])),
        NodeList.Of([new ColumnRef("doc")]))]);

    private static async Task ExecuteAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string> PlanAsync(DbDataSource source, string select)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var off = connection.CreateCommand();
        off.CommandText = "SET enable_seqscan = off";
        await off.ExecuteNonQueryAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN " + select;
        var plan = new System.Text.StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) plan.Append(reader.GetValue(0)).Append('\n');
        return plan.ToString();
    }
}
