// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header, the Skip constant with its use.
// HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: a SQLite reconcile to a key that differs only by the words IF NOT EXISTS keeps the old index (Canonical removes the words from the whole text); ORML-409 owes the fix or the decision.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// Round two, Security (A), real SQLite: a reconcile of a JSON-key term. SqliteMigrationUnit.Canonical removes the text
// "IF NOT EXISTS " from the whole SQL, so a key that holds that text compares equal to the key without it.
public sealed class RoundTwoSqliteDriftTests
{
    private const string Held = "HELD (section 803.8): ORML-409 owes the fix or the decision (ORML-289 FULL round 2).";

    private const string Index = "ix_rt_drift";

    private static ReconcileIndexes Reconcile(string key) => new([new ReconcileIndex(
        new CreateIndex(Index, "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", key).ToNode()])),
        NodeList.Of([new ColumnRef("doc")]))]);

    [Fact(DisplayName = "a reconcile to a key that differs only by the removed keyword replaces the index that guards the old key", Skip = Held)]
    public async Task Reconcile_replaces_a_key_that_differs_by_a_removed_keyword()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("round_two_drift.db") };
        await using var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await MigrationRunner.ApplyAsync(source, provider, [new CreateTable("docs", [new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile("p IF NOT EXISTS q")]);
        Assert.Contains("p IF NOT EXISTS q", await DefinitionAsync(source));

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile("p q")]);

        var definition = await DefinitionAsync(source);
        Assert.NotNull(definition);
        Assert.Contains("'p q'", definition);
        Assert.DoesNotContain("IF NOT EXISTS q", definition);
    }

    private static async Task<string?> DefinitionAsync(DbDataSource source)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '" + Index + "'";
        return (await command.ExecuteScalarAsync()) as string;
    }
}
