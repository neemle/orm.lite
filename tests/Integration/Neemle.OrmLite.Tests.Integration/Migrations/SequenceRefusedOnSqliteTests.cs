using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-287 (AC2, AC4): a migration that holds a sequence is refused on a real SQLite file by name before any statement of
// its unit, so the table it would have created does not exist and no version is recorded.
public sealed class SequenceRefusedOnSqliteTests
{
    private static Node Table => new CreateTable("made", NodeList.Of([new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)]));

    [Theory(DisplayName = "SQLite: a run of a version holding a sequence is refused by name, the table is not created and the version is not recorded")]
    [InlineData(nameof(CreateSequence))]
    [InlineData(nameof(DropSequence))]
    public async Task A_run_is_refused(string kind)
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        Node sequence = kind == nameof(CreateSequence) ? new CreateSequence("s") : new DropSequence("s");
        var version = MigrationContribution.Of("0100_seq", Reversibility.Irreversible, [Table, sequence]);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [version]));

        Assert.Equal(kind, refusal.Node);
        Assert.Equal(Capability.Sequence, refusal.Capability);
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'made'"));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '0100_seq'"));
    }

    [Fact(DisplayName = "SQLite: an earlier version of the same run applies nothing when a later one holds a sequence")]
    public async Task An_earlier_version_applies_nothing()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        var first = MigrationContribution.Of("0100_first", Reversibility.Irreversible, [Table]);
        var second = MigrationContribution.Of("0200_second", Reversibility.Irreversible, [new CreateSequence("s")]);

        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [first, second]));

        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'made'"));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM schema_migrations"));
    }

    [Fact(DisplayName = "SQLite: ApplyAsync of a list holding a sequence is refused by name and the table is not created")]
    public async Task Apply_is_refused()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");

        await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, [Table, new CreateSequence("s")]));

        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'made'"));
    }
}
