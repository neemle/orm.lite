using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Sequences;

public sealed class PostgresNextValueTests
{
    private static async Task<Scratch> OpenAsync(params Node[] operations)
    {
        var scratch = await Scratch.OpenAsync("postgres");
        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider,
            [MigrationContribution.Of("0100_sequences", Reversibility.Reversible, operations)]);
        return scratch;
    }

    [SkippableTheory(DisplayName = "PostgreSQL: the first value is the start, then each draw adds the increment")]
    [InlineData(10L, 5L)]
    [InlineData(-10L, -5L)]
    public async Task Start_and_increment_are_honoured(long start, long increment)
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", start, increment));

        var first = await scratch.Db.NextValueAsync("s");
        var second = await scratch.Db.NextValueAsync("s");
        var batch = await scratch.Db.NextValuesAsync("s", 3);

        Assert.Equal(start, first);
        Assert.Equal(start + increment, second);
        Assert.Equal(new[] { start + 2 * increment, start + 3 * increment, start + 4 * increment }, batch);
    }

    [SkippableFact(DisplayName = "PostgreSQL: a name that needs quoting is found by its exact text")]
    public async Task A_quoted_name_is_found()
    {
        await using var scratch = await OpenAsync(new CreateSequence("Order \"Nos\""));

        Assert.Equal(1, await scratch.Db.NextValueAsync("Order \"Nos\""));
        await Assert.ThrowsAsync<UnknownSequenceException>(() => scratch.Db.NextValueAsync("order \"nos\""));
    }

    [SkippableFact(DisplayName = "PostgreSQL: concurrent callers draw distinct values, one by one and in batches")]
    public async Task Concurrent_draws_are_distinct()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s"));

        var drawn = await Task.WhenAll(Enumerable.Range(0, 16).Select(async worker =>
        {
            var mine = new List<long>();
            for (var i = 0; i < 5; i++)
                if (worker % 2 == 0) mine.Add(await scratch.Db.NextValueAsync("s"));
                else mine.AddRange(await scratch.Db.NextValuesAsync("s", 4));
            Assert.Equal(mine.Order(), mine);
            return mine;
        }));

        var all = drawn.SelectMany(v => v).ToList();
        Assert.Equal(200, all.Count);
        Assert.Equal(200, all.Distinct().Count());
    }

    [SkippableFact(DisplayName = "PostgreSQL: a value drawn in a unit of work that rolls back is not issued again")]
    public async Task A_rolled_back_draw_is_not_reissued()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s"));
        long inside;
        await using (var unit = await UnitOfWork.BeginAsync(scratch.Db))
            inside = await unit.NextValueAsync("s");

        var after = await scratch.Db.NextValueAsync("s");

        Assert.Equal(1, inside);
        Assert.Equal(2, after);
    }

    [SkippableFact(DisplayName = "PostgreSQL: a missing sequence and a table of the same name are unknown sequences")]
    public async Task An_unknown_sequence_is_named()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s"));
        await scratch.ExecuteAsync("CREATE TABLE t (id bigint)");

        var missing = await Assert.ThrowsAsync<UnknownSequenceException>(() => scratch.Db.NextValueAsync("nope"));
        var table = await Assert.ThrowsAsync<UnknownSequenceException>(() => scratch.Db.NextValuesAsync("t", 2));

        Assert.Equal(("postgres", "nope"), (missing.Provider, missing.Name));
        Assert.Equal("t", table.Name);
        Assert.Equal(1, await scratch.Db.NextValueAsync("s"));
    }

    [SkippableTheory(DisplayName = "PostgreSQL: the end of the range is refused by name and never wraps")]
    [InlineData(long.MaxValue, 1L)]
    [InlineData(long.MinValue, -1L)]
    public async Task The_end_of_the_range_is_refused(long last, long increment)
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", last, increment));
        Assert.Equal(last, await scratch.Db.NextValueAsync("s"));

        var first = await Assert.ThrowsAsync<SequenceExhaustedException>(() => scratch.Db.NextValueAsync("s"));
        await Assert.ThrowsAsync<SequenceExhaustedException>(() => scratch.Db.NextValueAsync("s"));

        Assert.Equal(("postgres", "s"), (first.Provider, first.Name));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a unit of work that reached the end of the range is aborted and cannot commit")]
    public async Task An_exhausted_draw_aborts_the_unit()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", long.MaxValue, 1));
        Assert.Equal(long.MaxValue, await scratch.Db.NextValueAsync("s"));
        await using var unit = await UnitOfWork.BeginAsync(scratch.Db);

        await Assert.ThrowsAsync<SequenceExhaustedException>(() => unit.NextValueAsync("s"));
        var aborted = await Assert.ThrowsAsync<TransactionAbortedException>(() => unit.CommitAsync());

        Assert.Equal("postgres", aborted.Provider);
    }

    [SkippableFact(DisplayName = "PostgreSQL: a batch that passes the end is refused, and what it drew before the end is lost")]
    public async Task A_batch_over_the_end_is_refused()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", long.MaxValue - 1, 1));

        await Assert.ThrowsAsync<SequenceExhaustedException>(() => scratch.Db.NextValuesAsync("s", 3));

        await Assert.ThrowsAsync<SequenceExhaustedException>(() => scratch.Db.NextValueAsync("s"));
    }
}
