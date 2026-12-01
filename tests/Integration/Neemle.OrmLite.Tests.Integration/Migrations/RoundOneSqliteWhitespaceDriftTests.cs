// Provenance (ORML-289, FULL, round 1): reviewer-authored, placed unchanged except this header, the Skip constant with its use.
// HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: a SQLite reconcile of an index whose JSON key differs only in its spaces keeps the old index (Canonical collapses whitespace); ORML-409 owes the fix or the decision.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// Round one, LIGHT item L1 on real SQLite: a unique JSON-key index reconciled to a key that differs from the stored one only
// in its spaces keeps the old key, because SqliteMigrationUnit.Canonical collapses the whitespace of the stored text before
// it compares. The unique index then guards the wrong member.
public sealed class RoundOneSqliteWhitespaceDriftTests
{
    private const string Held = "HELD (section 803.8): ORML-409 owes the fix or the decision (ORML-289 FULL round 1).";

    private const string Index = "ix_round_one_key";

    private static ReconcileIndexes Unique(string key) => new([new ReconcileIndex(
        new CreateIndex(Index, "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", key).ToNode()]), true),
        NodeList.Of([new ColumnRef("doc")]))]);

    [Fact(DisplayName = "a unique JSON-key index reconciled to a key that differs only in its spaces is replaced, so the new key is the one it guards", Skip = Held)]
    public async Task Reconcile_replaces_a_unique_key_index_that_differs_only_in_spaces()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("round_one_whitespace.db") };
        DbDataSource source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await MigrationRunner.ApplyAsync(source, provider, [new CreateTable("docs", [new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);
        await MigrationRunner.ApplyAsync(source, provider, [Unique("a  b")]);

        await MigrationRunner.ApplyAsync(source, provider, [Unique("a b")]);

        var definition = await DefinitionAsync(source);
        Assert.NotNull(definition);
        Assert.Contains("'a b'", definition);
        Assert.DoesNotContain("'a  b'", definition);

        await InsertAsync(source, """{"a b":"1"}""");
        var duplicate = await Record.ExceptionAsync(() => InsertAsync(source, """{"a b":"1"}"""));
        Assert.NotNull(duplicate);
    }

    private static async Task<string?> DefinitionAsync(DbDataSource source)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '" + Index + "'";
        return (await command.ExecuteScalarAsync()) as string;
    }

    private static async Task InsertAsync(DbDataSource source, string json)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO docs (doc) VALUES ('" + json.Replace("'", "''") + "')";
        await command.ExecuteNonQueryAsync();
    }
}
