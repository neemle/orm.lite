// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header and the using of the Nodes namespace.
using System.Data.Common;
using System.Text.Encodings.Web;
using System.Text.Json;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// Round two, Security (A), real SQLite: every attack key is one literal. Each key adds exactly one index, the catalog lists it with
// the same literal, and the literal-key read of that key plans through it and finds the one document member it names. All keys
// share one document, so a key that bled into a neighbour would miss.
public sealed class RoundTwoSqliteKeyLiteralTests
{
    private const string IndexCount = "SELECT count(*) FROM sqlite_master WHERE type = 'index'";

    [Fact(DisplayName = "every attack key is one quoted literal on SQLite: one new index per key, planned by the same key's read")]
    public async Task Every_attack_key_is_one_literal_on_sqlite()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("round_two_literal.db") };
        await using var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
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
            var name = "ix_adv_" + i;
            var before = await ScalarAsync(source, IndexCount);
            await MigrationRunner.ApplyAsync(source, provider,
                new MigrationBuilder(provider).CreateIndex(name, "docs", IndexTerm.JsonKeyOf("doc", keys[i])).Nodes);

            Assert.Equal(before + 1, await ScalarAsync(source, IndexCount));
            var definition = await DefinitionAsync(source, name);
            Assert.NotNull(definition);
            Assert.Contains(RoundTwoAttackKeys.Literal(keys[i]), definition);

            var read = "orm_json_text(doc, " + RoundTwoAttackKeys.Literal(keys[i]) + ") = 'v" + i + "'";
            Assert.Contains(name + " ", await PlanAsync(source, "SELECT id FROM docs WHERE " + read));
            Assert.Equal(1L, await ScalarAsync(source, "SELECT count(*) FROM docs WHERE " + read));
        }

        Assert.Equal((long)keys.Length, await ScalarAsync(source,
            "SELECT count(*) FROM sqlite_master WHERE type = 'index' AND substr(name, 1, 7) = 'ix_adv_'"));
    }

    private static async Task ExecuteAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string?> DefinitionAsync(DbDataSource source, string index)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '" + index + "'";
        return (await command.ExecuteScalarAsync()) as string;
    }

    private static async Task<string> PlanAsync(DbDataSource source, string select)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + select;
        var plan = new System.Text.StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) plan.Append(reader.GetValue(3)).Append('\n');
        return plan.ToString();
    }
}
