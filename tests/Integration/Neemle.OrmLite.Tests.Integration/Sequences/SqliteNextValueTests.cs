using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Sequences;

public sealed class SqliteNextValueTests
{
    private static OrmLiteOptions Impatient(Scratch scratch) =>
        new() { Provider = "sqlite", Path = scratch.SqlitePath, Pooling = false, BusyTimeoutSeconds = 1 };

    [Fact(DisplayName = "SQLite: a Script runs a sequence operation among its members, and two of them in one Script are refused")]
    public async Task A_script_runs_a_sequence_operation()
    {
        await using var scratch = await OpenAsync(new Script(
        [
            new CreateSequence("s", 10, 5),
            new CreateTable("scripted", [new ColumnDef("a", new TypeRef(ColumnType.Int64))]),
        ]));

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(
            () => ApplyAsync(scratch, new Script([new CreateSequence("a"), new CreateSequence("b")])));

        Assert.Contains("sequences", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(10, await scratch.Db.NextValueAsync("s"));
        await ApplyAsync(scratch, new Script([new DropSequence("s", IfExists: false)]));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM orm_sequences"));
    }

    [Fact(DisplayName = "SQLite: with one connection a context draw queues behind an open unit past the busy timeout, until it is cancelled or the unit ends")]
    public async Task A_context_draw_queues_behind_an_open_unit()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s"));
        await using var narrow = await OrmLite.OpenAsync(Impatient(scratch));
        await using var unit = await UnitOfWork.BeginAsync(narrow);
        Assert.Equal(1, await unit.NextValueAsync("s"));
        using var cancel = new CancellationTokenSource();

        var given = narrow.NextValueAsync("s", cancel.Token);
        await Assert.ThrowsAsync<TimeoutException>(() => given.WaitAsync(TimeSpan.FromSeconds(1.6)));
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => given);
        var kept = narrow.NextValueAsync("s");
        await Waits.StaysPending(kept);
        await unit.CommitAsync();
        await unit.DisposeAsync();

        Assert.Equal(2, await kept.Within());
    }

    [Fact(DisplayName = "SQLite: with a raised limit a context draw waits for the write lock: served when the unit ends in time, busy past the timeout")]
    public async Task A_context_draw_waits_for_the_write_lock()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s"));
        await using (var unit = await UnitOfWork.BeginAsync(scratch.Db))
        {
            Assert.Equal(1, await unit.NextValueAsync("s"));
            var waiting = scratch.Db.NextValueAsync("s");
            await Waits.StaysPending(waiting);
            await unit.CommitAsync();
            Assert.Equal(2, await waiting.Within());
        }

        await using var impatient = await IntegrationAdmission.OpenAsync(Impatient(scratch));
        await using var held = await UnitOfWork.BeginAsync(impatient);
        var busy = await Assert.ThrowsAsync<SqliteException>(() => impatient.NextValueAsync("s").Within());

        Assert.True(SqliteWriterGate.IsGateWait(busy), busy.Message);
    }

    private static async Task<Scratch> OpenAsync(params Node[] operations)
    {
        var scratch = await Scratch.OpenAsync("sqlite", widenSqlite: true);
        if (operations.Length > 0) await ApplyAsync(scratch, operations);
        return scratch;
    }

    private static Task ApplyAsync(Scratch scratch, params Node[] operations) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, operations);

    private static Task<string?> TablesAsync(Scratch scratch) =>
        scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'orm_sequences'");

    private static Task<string?> LastAsync(Scratch scratch) =>
        scratch.ScalarAsync("SELECT last FROM orm_sequences WHERE name = 's'");

    [Theory(DisplayName = "SQLite: the first value is the start, then each draw adds the increment, on an engine that has RETURNING")]
    [InlineData(10L, 5L)]
    [InlineData(-10L, -5L)]
    [InlineData(10L, -5L)]
    public async Task Start_and_increment_are_honoured(long start, long increment)
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", start, increment));

        var first = await scratch.Db.NextValueAsync("s");
        var second = await scratch.Db.NextValueAsync("s");
        var batch = await scratch.Db.NextValuesAsync("s", 3);

        Assert.Equal(start, first);
        Assert.Equal(start + increment, second);
        Assert.Equal(new[] { start + 2 * increment, start + 3 * increment, start + 4 * increment }, batch);
        Assert.True(Version.Parse((await scratch.ScalarAsync("SELECT sqlite_version()"))!) >= SqliteProvider.MinimumVersion);
    }

    [Fact(DisplayName = "SQLite: a first draw that is a batch starts at the start")]
    public async Task A_first_batch_starts_at_the_start()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", 100, 10));

        Assert.Equal(new[] { 100L, 110L, 120L }, await scratch.Db.NextValuesAsync("s", 3));
        Assert.Equal(130, await scratch.Db.NextValueAsync("s"));
    }

    [Fact(DisplayName = "SQLite: the sequence table is made by the first CreateSequence and stays when the sequence is dropped")]
    public async Task The_table_is_lazy_and_stays()
    {
        await using var scratch = await OpenAsync();
        Assert.Equal("0", await TablesAsync(scratch));

        await ApplyAsync(scratch, new CreateSequence("s"));
        Assert.Equal(1, await scratch.Db.NextValueAsync("s"));
        await ApplyAsync(scratch, new DropSequence("s", IfExists: false));

        await Assert.ThrowsAsync<UnknownSequenceException>(() => scratch.Db.NextValueAsync("s"));
        Assert.Equal("1", await TablesAsync(scratch));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM orm_sequences"));
    }

    [Fact(DisplayName = "SQLite: an unknown sequence is named, before and after the sequence table exists, on a context and in a unit")]
    public async Task An_unknown_sequence_is_named()
    {
        await using var scratch = await OpenAsync();
        var early = await Assert.ThrowsAsync<UnknownSequenceException>(() => scratch.Db.NextValueAsync("nope"));
        await using (var unit = await UnitOfWork.BeginAsync(scratch.Db))
            await Assert.ThrowsAsync<UnknownSequenceException>(() => unit.NextValueAsync("nope"));

        await ApplyAsync(scratch, new CreateSequence("s"));
        var late = await Assert.ThrowsAsync<UnknownSequenceException>(() => scratch.Db.NextValuesAsync("nope", 2));
        await using (var unit = await UnitOfWork.BeginAsync(scratch.Db))
        {
            await Assert.ThrowsAsync<UnknownSequenceException>(() => unit.NextValueAsync("S"));
            Assert.Equal(1, await unit.NextValueAsync("s"));
            await unit.CommitAsync();
        }

        Assert.Equal(("sqlite", "nope"), (early.Provider, early.Name));
        Assert.Equal("nope", late.Name);
        Assert.Equal("1", await LastAsync(scratch));
    }

    [Fact(DisplayName = "SQLite: concurrent context draws and committed units take distinct values, one by one and in batches")]
    public async Task Concurrent_draws_are_distinct()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s"));

        var drawn = await Task.WhenAll(Enumerable.Range(0, 16).Select(worker => Task.Run(async () =>
        {
            var mine = new List<long>();
            for (var i = 0; i < 5; i++)
                if (worker % 4 == 0) mine.Add(await scratch.Db.NextValueAsync("s"));
                else if (worker % 4 == 1) mine.AddRange(await scratch.Db.NextValuesAsync("s", 4));
                else
                {
                    await using var unit = await UnitOfWork.BeginAsync(scratch.Db);
                    mine.Add(await unit.NextValueAsync("s"));
                    await unit.CommitAsync();
                }
            Assert.Equal(mine.Order(), mine);
            return mine;
        })));

        var all = drawn.SelectMany(v => v).Order().ToList();
        Assert.Equal(Enumerable.Range(1, 140).Select(v => (long)v), all);
    }

    [Fact(DisplayName = "SQLite: a value drawn in a unit that rolls back is issued again, and a context draw never is")]
    public async Task A_rolled_back_draw_is_reissued()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s"));
        var kept = await scratch.Db.NextValueAsync("s");
        long inside;
        await using (var unit = await UnitOfWork.BeginAsync(scratch.Db))
            inside = await unit.NextValueAsync("s");

        var again = await scratch.Db.NextValueAsync("s");

        Assert.Equal(1, kept);
        Assert.Equal(2, inside);
        Assert.Equal(2, again);
    }

    [Theory(DisplayName = "SQLite: the end of the range is refused by name, never wraps and leaves the state as it was")]
    [InlineData(long.MaxValue, 1L)]
    [InlineData(long.MinValue, -1L)]
    public async Task The_end_of_the_range_is_refused(long last, long increment)
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", last, increment));
        Assert.Equal(last, await scratch.Db.NextValueAsync("s"));

        var first = await Assert.ThrowsAsync<SequenceExhaustedException>(() => scratch.Db.NextValueAsync("s"));
        await Assert.ThrowsAsync<SequenceExhaustedException>(() => scratch.Db.NextValuesAsync("s", 2));

        Assert.Equal(("sqlite", "s"), (first.Provider, first.Name));
        Assert.Equal(last.ToString(System.Globalization.CultureInfo.InvariantCulture), await LastAsync(scratch));
    }

    [Theory(DisplayName = "SQLite: a batch that would pass the end takes nothing, and one that ends on it is served")]
    [InlineData(long.MaxValue - 1, 1L)]
    [InlineData(long.MinValue + 1, -1L)]
    public async Task A_batch_over_the_end_takes_nothing(long start, long increment)
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", start, increment));

        await Assert.ThrowsAsync<SequenceExhaustedException>(() => scratch.Db.NextValuesAsync("s", 3));

        Assert.Equal(new[] { start, start + increment }, await scratch.Db.NextValuesAsync("s", 2));
    }

    [Theory(DisplayName = "SQLite: the largest increments reach the end of the range once and are then refused")]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public async Task The_largest_increments_are_guarded(long increment)
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", 0, increment));

        Assert.Equal(0, await scratch.Db.NextValueAsync("s"));
        Assert.Equal(increment, await scratch.Db.NextValueAsync("s"));
        await Assert.ThrowsAsync<SequenceExhaustedException>(() => scratch.Db.NextValueAsync("s"));
    }

    [Fact(DisplayName = "SQLite: a batch whose step does not fit a long is refused though its values would")]
    public async Task A_batch_whose_step_overflows_is_refused()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", long.MinValue, long.MaxValue));

        await Assert.ThrowsAsync<SequenceExhaustedException>(() => scratch.Db.NextValuesAsync("s", 3));

        Assert.Equal(new[] { long.MinValue, -1L }, await scratch.Db.NextValuesAsync("s", 2));
    }

    [Fact(DisplayName = "SQLite: a guarded CreateSequence over an existing sequence changes nothing")]
    public async Task A_guarded_create_does_not_overwrite()
    {
        await using var scratch = await OpenAsync(new CreateSequence("s", 10, 5));
        Assert.Equal(10, await scratch.Db.NextValueAsync("s"));

        await ApplyAsync(scratch, new CreateSequence("s", 100, 1));

        Assert.Equal(15, await scratch.Db.NextValueAsync("s"));
    }

    [Fact(DisplayName = "SQLite: the derived Down of a guarded create drops the row its own version made and no other")]
    public async Task The_derived_down_drops_its_own_row()
    {
        await using var scratch = await OpenAsync();
        var first = MigrationContribution.Of("0100_first", Reversibility.Reversible, [new CreateSequence("held")]);
        var second = MigrationContribution.Of(
            "0200_second", Reversibility.Reversible, [new CreateSequence("held"), new CreateSequence("own")]);
        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [first, second]);

        await MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, second);

        Assert.Equal("held", await scratch.ScalarAsync("SELECT group_concat(name) FROM orm_sequences"));
        await MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, first);
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM orm_sequences"));
    }

    [Fact(DisplayName = "SQLite: the sequence table the library made is no drift and no extra table to schema-diff")]
    public async Task The_library_table_is_invisible_to_schema_diff()
    {
        await using var scratch = await OpenAsync();
        var model = OrmSchema.Of("it_sequence_model", EntityDescriptor.Of("Numbered", "numbered", true)
            .Property("A", "a", ColumnType.Int64, false, true));
        await scratch.Db.MigrateAsync(model.Contributions());
        await ApplyAsync(scratch, new CreateSequence("s"));

        var report = await DevelopmentSchemaSync.PreviewAsync(scratch.Db, model);

        Assert.Equal(SchemaDiffStatus.NoOp, report.Status);
    }

    [Fact(DisplayName = "SQLite: a user table of that name found by CreateSequence is refused by name and left as it was")]
    public async Task A_foreign_table_is_refused()
    {
        await using var scratch = await OpenAsync();
        await scratch.ExecuteAsync("CREATE TABLE orm_sequences (name TEXT PRIMARY KEY)");

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(scratch, new CreateSequence("s")));

        Assert.Contains("'orm_sequences'", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM orm_sequences"));
    }
}
