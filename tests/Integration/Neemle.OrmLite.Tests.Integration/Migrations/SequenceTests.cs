using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-287 (AC2, AC3, AC4): CreateSequence and DropSequence on PostgreSQL, read back through the driver, the library has
// no reader for a sequence. The engine's own rules for start and increment are not copied by the library; one case each
// way shows what the engine answers.
public sealed class SequenceTests
{
    private static Task ApplyAsync(Scratch scratch, params Node[] operations) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, operations);

    private static async Task<long> NextAsync(Scratch scratch, string sequence) =>
        long.Parse((await scratch.ScalarAsync("SELECT nextval('" + sequence + "')"))!);

    private static async Task<long[]> NextAsync(Scratch scratch, string sequence, int count)
    {
        var values = new long[count];
        for (var i = 0; i < count; i++) values[i] = await NextAsync(scratch, sequence);
        return values;
    }

    private static async Task<bool> ExistsAsync(Scratch scratch, string sequence) =>
        await scratch.ScalarAsync("SELECT count(*) FROM pg_class WHERE relkind = 'S' AND relname = '" + sequence + "'") == "1";

    private static Task<Scratch> OpenAsync() => Scratch.OpenAsync("postgres");

    [SkippableFact(DisplayName = "PostgreSQL: a sequence hands out its start, then steps by its increment")]
    public async Task A_sequence_steps_from_its_start()
    {
        await using var scratch = await OpenAsync();

        await ApplyAsync(scratch, new CreateSequence("seq_a", 10, 5), new CreateSequence("seq_default"));

        Assert.Equal(new long[] { 10, 15, 20 }, await NextAsync(scratch, "seq_a", 3));
        Assert.Equal(new long[] { 1, 2 }, await NextAsync(scratch, "seq_default", 2));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a descending sequence with a negative start counts down from it")]
    public async Task A_negative_sequence_counts_down()
    {
        await using var scratch = await OpenAsync();

        await ApplyAsync(scratch, new CreateSequence("seq_down", -1, -1));

        Assert.Equal(new long[] { -1, -2, -3 }, await NextAsync(scratch, "seq_down", 3));
    }

    [SkippableFact(DisplayName = "PostgreSQL: the largest and the smallest start the literals can hold are accepted")]
    public async Task The_extreme_literals_are_accepted()
    {
        await using var scratch = await OpenAsync();

        await ApplyAsync(scratch, new CreateSequence("seq_max", long.MaxValue, 1), new CreateSequence("seq_min", long.MinValue, -1));

        Assert.Equal(long.MaxValue, await NextAsync(scratch, "seq_max"));
        Assert.Equal(long.MinValue, await NextAsync(scratch, "seq_min"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: creating a sequence that exists is a no-op with ifNotExists, and keeps its position and its options")]
    public async Task IfNotExists_skips_an_existing_sequence()
    {
        await using var scratch = await OpenAsync();
        await ApplyAsync(scratch, new CreateSequence("seq_a", 10, 5));
        Assert.Equal(10, await NextAsync(scratch, "seq_a"));

        await ApplyAsync(scratch, new CreateSequence("seq_a", 100, 7, true));

        Assert.Equal(15, await NextAsync(scratch, "seq_a"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: creating a sequence that exists fails without ifNotExists and rolls the whole unit back")]
    public async Task Without_ifNotExists_an_existing_sequence_fails()
    {
        await using var scratch = await OpenAsync();
        await ApplyAsync(scratch, new CreateSequence("seq_a"));
        var table = new CreateTable("made", NodeList.Of([new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)]));

        await Assert.ThrowsAnyAsync<DbException>(() => ApplyAsync(scratch, table, new CreateSequence("seq_a", 1, 1, false)));

        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname = 'made'"));
    }

    [SkippableTheory(DisplayName = "PostgreSQL: the engine, not the library, refuses a start that its own sign rules do not allow")]
    [InlineData(0L, 1L)]
    [InlineData(1L, -1L)]
    [InlineData(1L, 0L)]
    public async Task The_engine_refuses_what_it_refuses(long start, long increment)
    {
        await using var scratch = await OpenAsync();

        await Assert.ThrowsAnyAsync<DbException>(() => ApplyAsync(scratch, new CreateSequence("seq_bad", start, increment)));

        Assert.False(await ExistsAsync(scratch, "seq_bad"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: DropSequence removes a sequence, is a no-op on a missing one with ifExists and fails without it")]
    public async Task A_sequence_is_dropped()
    {
        await using var scratch = await OpenAsync();
        await ApplyAsync(scratch, new CreateSequence("seq_a"));
        Assert.True(await ExistsAsync(scratch, "seq_a"));

        await ApplyAsync(scratch, new DropSequence("seq_a"));
        await ApplyAsync(scratch, new DropSequence("seq_a"));
        await ApplyAsync(scratch, new DropSequence("seq_a", true));

        Assert.False(await ExistsAsync(scratch, "seq_a"));
        await Assert.ThrowsAnyAsync<DbException>(() => ApplyAsync(scratch, new DropSequence("seq_a", false)));
    }

    [SkippableFact(DisplayName = "PostgreSQL: the derived Down of CreateSequence drops the sequence it created, "
        + "and leaves one that ifNotExists had skipped because it was there before")]
    public async Task The_derived_down_drops_the_sequence()
    {
        await using var scratch = await OpenAsync();
        var made = MigrationContribution.Of("0100_seq", Reversibility.Reversible, [new CreateSequence("seq_made")]);
        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [made]);
        Assert.True(await ExistsAsync(scratch, "seq_made"));

        await MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, made);

        Assert.False(await ExistsAsync(scratch, "seq_made"));
        await scratch.ExecuteAsync("CREATE SEQUENCE seq_earlier");
        var skipped = MigrationContribution.Of("0200_seq", Reversibility.Reversible, [new CreateSequence("seq_earlier")]);
        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [skipped]);
        await MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, skipped);
        Assert.True(await ExistsAsync(scratch, "seq_earlier"));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a hand-built node with an increment of zero reaches the engine, which refuses it, and nothing is created")]
    public async Task A_zero_increment_is_the_engines_to_refuse()
    {
        await using var scratch = await OpenAsync();

        await Assert.ThrowsAnyAsync<DbException>(() => ApplyAsync(scratch, new CreateSequence("seq_zero", 1, 0)));

        Assert.False(await ExistsAsync(scratch, "seq_zero"));
    }
}
