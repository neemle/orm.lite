using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Sharding;

// ORML-133 AC-133-03 on real files: initialize, upgrade, reopen and repeat reach every file's schema, history and data
// identically; a failure on one file is reported per file with nothing rolled back across files, and a rerun resumes.
public sealed class SqliteShardMigrationTests
{
    private static ShardMigrationPlan Evolving() => new("shard_orders",
    [
        MigrationContribution.Of("v1", Reversibility.Irreversible, [new CreateTable("shard_orders", NodeList.Create(
        [
            new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true),
            new ColumnDef("customer", new TypeRef(ColumnType.Int64), false),
            new ColumnDef("note", new TypeRef(ColumnType.Text), false),
        ]))]),
    ]);

    private static ShardMigrationPlan WithQty(ShardMigrationPlan plan) => plan.Then("v2",
        new AddColumn("shard_orders", new ColumnDef("qty", new TypeRef(ColumnType.Int32))));

    private static ShardMigrationPlan WithIndex(ShardMigrationPlan plan) => plan.Then("v2",
        new CreateIndex("ix_shard_orders_note", "shard_orders", NodeList.Create([new ColumnRef("note")])));

    [Fact(DisplayName
        = "a first version then an additive version reach every file, keep the existing rows and repeat as no-ops")]
    public async Task Init_then_update_then_repeat()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.OpenAsync();
        var first = await table.MigrateAsync(ShardHarness.Baseline());
        foreach (var key in Enumerable.Range(0, 6)) await table.InsertAsync(ShardHarness.Order(key));
        var before = Enumerable.Range(0, 2).Select(slot => ShardOracle.Rows(h.PathOf(slot))).ToList();

        var second = await table.MigrateAsync(WithIndex(ShardHarness.Baseline()));
        var third = await table.MigrateAsync(WithIndex(ShardHarness.Baseline()));

        Assert.All(first.Slots, s => Assert.Equal((ShardSlotOutcome.Applied, true), (s.Outcome, s.Created)));
        Assert.All(second.Slots, s => Assert.Equal((ShardSlotOutcome.Applied, false), (s.Outcome, s.Created)));
        Assert.All(third.Slots, s => Assert.Equal(ShardSlotOutcome.AlreadyCurrent, s.Outcome));
        for (var slot = 0; slot < 2; slot++)
        {
            Assert.Equal(["v1", "v2"], ShardOracle.Versions(h.PathOf(slot)));
            Assert.Equal(["ix_shard_orders_note"], ShardOracle.Indexes(h.PathOf(slot)));
            Assert.Equal(before[slot], ShardOracle.Rows(h.PathOf(slot)));
            Assert.Equal(3, ShardOracle.Rows(h.PathOf(slot)).Count);
        }
    }

    [Fact(DisplayName
        = "an added column reaches every file and the history records it once, on first run and on repeat")]
    public async Task Added_column_reaches_every_file()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.OpenAsync();

        await table.MigrateAsync(Evolving());
        Assert.Equal(["id", "customer", "note"], ShardOracle.Columns(h.PathOf(0)));
        await table.MigrateAsync(WithQty(Evolving()));
        var repeat = await table.MigrateAsync(WithQty(Evolving()));

        Assert.All(repeat.Slots, s => Assert.Equal(ShardSlotOutcome.AlreadyCurrent, s.Outcome));
        for (var slot = 0; slot < 2; slot++)
        {
            Assert.Equal(["id", "customer", "note", "qty"], ShardOracle.Columns(h.PathOf(slot)));
            Assert.Equal(["v1", "v2"], ShardOracle.Versions(h.PathOf(slot)));
        }
    }

    [Fact(DisplayName
        = "a unique index that one file cannot take stops the run there: earlier files keep it, the failing file " +
            "keeps v1 only, later ones are untouched")]
    public async Task Failure_on_the_middle_file_is_reported_per_file()
    {
        using var h = new ShardHarness(3);
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.OpenAsync();
        await table.MigrateAsync(ShardHarness.Baseline());
        await table.InsertAsync(ShardHarness.Order(0, "a"));
        await table.InsertAsync(ShardHarness.Order(1, "dup"));
        await table.InsertAsync(ShardHarness.Order(4, "dup"));
        await table.InsertAsync(ShardHarness.Order(2, "z"));
        var unique = new CreateIndex("ux_shard_orders_note", "shard_orders", NodeList.Create([new ColumnRef("note")]),
            true);
        var plan = ShardHarness.Baseline().Then("v2", unique);

        var stopped = await Assert.ThrowsAsync<ShardMigrationException>(() => table.MigrateAsync(plan));

        Assert.Equal([ShardSlotOutcome.Applied, ShardSlotOutcome.Failed, ShardSlotOutcome.NotStarted],
            stopped.Report.Slots.Select(s => s.Outcome));
        Assert.Equal(["v1", "v2"], ShardOracle.Versions(h.PathOf(0)));
        Assert.Equal(["ux_shard_orders_note"], ShardOracle.Indexes(h.PathOf(0)));
        Assert.Equal(["v1"], ShardOracle.Versions(h.PathOf(1)));
        Assert.Empty(ShardOracle.Indexes(h.PathOf(1)));
        Assert.Equal(["v1"], ShardOracle.Versions(h.PathOf(2)));
        Assert.Equal(["v1"], stopped.Report.Slots[1].AppliedVersions);
        Assert.False(stopped.Report.Complete);

        Assert.Equal(1, await table.DeleteAsync(4, await FindAsync(h, 1, 4)));
        var resumed = await table.MigrateAsync(plan);

        Assert.Equal([ShardSlotOutcome.AlreadyCurrent, ShardSlotOutcome.Applied, ShardSlotOutcome.Applied],
            resumed.Slots.Select(s => s.Outcome));
        for (var slot = 0; slot < 3; slot++) Assert.Equal(["v1", "v2"], ShardOracle.Versions(h.PathOf(slot)));
    }

    private static Task<Guid> FindAsync(ShardHarness h, int slot, long customer) =>
        Task.FromResult(ShardOracle.Rows(h.PathOf(slot)).Single(r => r.Customer == customer).Id);

    [Fact(DisplayName
        = "a half-initialized fleet (one file missing) is completed: only the absent file is created and nothing " +
            "else changes")]
    public async Task Missing_file_is_created_and_the_others_are_untouched()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using (var first = await h.InitializedAsync()) await first.InsertAsync(ShardHarness.Order(0, "kept"));
        ShardHarness.Remove(h.PathOf(1));
        var before = ShardOracle.Hash(h.PathOf(0));

        await using var table = await h.OpenAsync();
        var report = await table.MigrateAsync(ShardHarness.Baseline());

        Assert.Equal([(ShardSlotOutcome.AlreadyCurrent, false), (ShardSlotOutcome.Applied, true)],
            report.Slots.Select(s => (s.Outcome, s.Created)));
        Assert.Equal(before, ShardOracle.Hash(h.PathOf(0)));
        Assert.Equal(["v1"], ShardOracle.Versions(h.PathOf(1)));
    }

    [Fact(DisplayName = "a plan naming another table, a drop or raw text is refused before any file is created")]
    public async Task Invalid_plans_create_nothing()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using var table = await h.OpenAsync();
        var other = Evolving().Then("v2", new DropTable("shard_orders"));

        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.MigrateAsync(other));

        Assert.Equal(ShardingRefusalKind.InvalidMigrationPlan, refusal.Kind);
        Assert.Empty(Directory.GetFileSystemEntries(h.Directory));
    }

    [Fact(DisplayName
        = "a file of the layout that holds a history the plan does not know refuses the whole run before any change")]
    public async Task Foreign_history_refuses_without_change()
    {
        using var h = new ShardHarness();
        if (!h.Positive) { await h.AssertRefusedAsync(); return; }
        await using (var first = await h.InitializedAsync()) { }
        ShardHarness.Remove(h.PathOf(1));
        var before = ShardOracle.Hash(h.PathOf(0));

        await using var table = await h.OpenAsync();
        var foreign = new ShardMigrationPlan("shard_orders",
            [MigrationContribution.Of("v0", Reversibility.Irreversible,
                [ShardHarness.Baseline().Contributions[0].Nodes!.Invoke(
                Sqlite.SqliteProvider.Instance)[0]])]);

        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.MigrateAsync(foreign));

        Assert.Equal(ShardingRefusalKind.IdentityMismatch, refusal.Kind);
        Assert.Equal(before, ShardOracle.Hash(h.PathOf(0)));
        Assert.False(File.Exists(h.PathOf(1)));
    }
}
