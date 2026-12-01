using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-289 AC3 and AC6 through the reconcile path of each engine: PostgreSQL compares the engine's own text of a probe index
// with the live one, SQLite compares the stored CREATE text with the rendered one; the key literal is nested twice on
// PostgreSQL (inside the statement text that is itself a literal of a DO block), so the key is a quote and a dollar tag.
internal sealed class ReconcileJsonKey(DbDataSource source, ISqlProvider provider, bool sqlite)
{
    private const string Index = "ix_rec_key";

    private static ReconcileIndexes Reconcile(string key, IndexMethod method = default, string column = "doc") =>
        new([new ReconcileIndex(
            new CreateIndex(
                Index, "docs",
                NodeList.Of([method.IsInverted ? new ColumnRef(column) : IndexTerm.JsonKeyOf(column, key).ToNode()]))
            { Method = method },
            NodeList.Of([new ColumnRef(column)]))]);

    public async Task RunAsync()
    {
        const string first = "it's $orm$ ; x";
        const string second = "other '$orm$' key";

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(first)]);
        var created = await DefinitionAsync();
        Assert.NotNull(created);
        Assert.Contains("$orm$", created);

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(first)]);
        Assert.Equal(created, await DefinitionAsync());

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(second)]);
        var replaced = await DefinitionAsync();
        Assert.NotEqual(created, replaced);
        Assert.Contains("other", replaced);
        Assert.DoesNotContain("it''s", replaced);
    }

    // PostgreSQL only: the method is part of what drift compares, so the same name and column with another method is replaced.
    public async Task MethodDriftAsync()
    {
        await MigrationRunner.ApplyAsync(source, provider, [Reconcile("k", column: "doc")]);
        Assert.DoesNotContain("USING gin", await DefinitionAsync());

        await MigrationRunner.ApplyAsync(source, provider,
            [Reconcile("k", IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment), "doc")]);

        Assert.Contains("USING gin", await DefinitionAsync());
        Assert.Contains("jsonb_path_ops", await DefinitionAsync());
    }

    private async Task<string?> DefinitionAsync()
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sqlite
            ? "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '" + Index + "'"
            : "SELECT indexdef FROM pg_indexes WHERE indexname = '" + Index + "'";
        return (await command.ExecuteScalarAsync()) as string;
    }
}
