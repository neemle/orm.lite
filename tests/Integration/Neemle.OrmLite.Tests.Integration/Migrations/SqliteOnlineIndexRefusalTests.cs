using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SqliteOnlineIndexRefusalTests
{
    [Fact(DisplayName = "SQLite refuses a concurrent index by name, the earlier pending version applies nothing and the history is untouched")]
    public async Task A_run_is_refused()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        var first = MigrationContribution.Of(
            "0100_first",
            Reversibility.Irreversible,
            [new CreateTable("made", [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)])]);
        var second = MigrationContribution.Of(
            "0200_ix",
            Reversibility.Irreversible,
            [new CreateIndex("made_ix", "made", [new ColumnRef("id")]) { Concurrently = true }]);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [first, second]));

        Assert.Equal(Capability.OnlineIndex, refusal.Capability);
        Assert.Equal("CreateIndex", refusal.Node);
        Assert.Equal("made", refusal.Table);
        Assert.Contains("made_ix", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'made'"));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations"));
    }
}
