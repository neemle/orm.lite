using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SequenceRefusedOnSqliteTests
{
    private static Node Table => new CreateTable("made", NodeList.Of([new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)]));

    [Theory(DisplayName = "SQLite: a run of a version holding a refused sequence operation names the sequence, the table is not created and the version is not recorded")]
    [InlineData(nameof(CreateSequence), "held")]
    [InlineData(nameof(DropSequence), "missing")]
    public async Task A_run_is_refused(string kind, string name)
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, [new CreateSequence("held")]);
        Node sequence = kind == nameof(CreateSequence)
            ? new CreateSequence(name, IfNotExists: false)
            : new DropSequence(name, IfExists: false);
        var version = MigrationContribution.Of("0100_seq", Reversibility.Irreversible, [Table, sequence]);

        var refusal = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [version]));

        Assert.Contains($"'{name}'", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'made'"));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '0100_seq'"));
    }

    [Fact(DisplayName = "SQLite: an earlier version of the same run stays applied and the refused one leaves nothing, the lazy sequence table included")]
    public async Task An_earlier_version_stays_applied()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        var first = MigrationContribution.Of("0100_first", Reversibility.Irreversible, [Table]);
        var second = MigrationContribution.Of(
            "0200_second", Reversibility.Irreversible, [new CreateSequence("s"), new DropSequence("missing", IfExists: false)]);

        await Assert.ThrowsAsync<UnknownSequenceException>(() =>
            MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [first, second]));

        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'made'"));
        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations"));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'orm_sequences'"));
    }

    [Fact(DisplayName = "SQLite: ApplyAsync of a list holding a refused sequence operation leaves the table uncreated")]
    public async Task Apply_is_refused()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");

        await Assert.ThrowsAsync<UnknownSequenceException>(() => MigrationRunner.ApplyAsync(
            scratch.Db.DataSource, scratch.Db.Provider, [Table, new DropSequence("s", IfExists: false)]));

        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'made'"));
    }
}
