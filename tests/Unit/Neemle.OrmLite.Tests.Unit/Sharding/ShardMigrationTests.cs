using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Sharding;

// ORML-133 AC-133-03: one explicit plan over every slot in order, every knowable refusal BEFORE any file changes, and a
// report that says per slot what is committed, never a global rollback or success. The slots are scripted doubles.
// The two classes share the one registered double of ShardFixtures, so they never run at the same time.
[Collection("ShardFake")]
public sealed class ShardMigrationTests
{
    private static async Task<(ShardedTable<ShardRow> Table, ShardFixtures.FakeSlots Slots,
        ShardFixtures.Journal Journal)> OpenAsync(int n = 3)
    {
        var (_, journal, slots) = ShardFixtures.Reset();
        var table = await OrmLite.OpenShardedAsync(ShardFixtures.Layout(n), ShardFixtures.Binding());
        return (table, slots, journal);
    }

    private static ShardMigrationPlan Plan() =>
        ShardFixtures.Binding().Baseline("v1").Then("v2", new AddColumn("shard_rows", new ColumnDef("qty",
            new TypeRef(ColumnType.Int32))));

    [Fact(DisplayName
        = "an empty fleet creates every file in slot order, applies the plan and reports Applied for each")]
    public async Task Initializes_every_slot_in_order()
    {
        var (table, _, journal) = await OpenAsync();

        var report = await table.MigrateAsync(Plan());

        Assert.True(report.Complete);
        Assert.All(report.Slots, s => Assert.True(s.Created));
        Assert.All(report.Slots, s => Assert.Equal(ShardSlotOutcome.Applied, s.Outcome));
        Assert.Equal(["slot-0", "slot-1", "slot-2"], report.Slots.Select(s => s.ShardId));
        Assert.Equal(["v1", "v2"], report.Slots[0].AppliedVersions);
        var creates = journal.Calls.Where(c => c.StartsWith("create") || c.StartsWith("migrate")).ToList();
        Assert.Equal(["create 0", "migrate 0", "create 1", "migrate 1", "create 2", "migrate 2"], creates);
    }

    [Fact(DisplayName = "a rerun finds every file current, creates nothing and migrates nothing new")]
    public async Task Rerun_changes_nothing()
    {
        var (table, slots, _) = await OpenAsync();
        slots.State = _ => new ShardSlotState(true, ["v1", "v2"]);

        var report = await table.MigrateAsync(Plan());

        Assert.All(report.Slots, s => Assert.Equal(ShardSlotOutcome.AlreadyCurrent, s.Outcome));
        Assert.All(report.Slots, s => Assert.False(s.Created));
        Assert.Empty(slots.Created);
    }

    [Fact(DisplayName = "a file holding a version the plan does not know refuses every slot before anything changes")]
    public async Task Foreign_history_refuses_before_any_change()
    {
        var (table, slots, journal) = await OpenAsync();
        slots.State = i => i == 2 ? new ShardSlotState(true, ["v1", "zz-foreign"]) : ShardSlotState.Absent;

        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.MigrateAsync(Plan()));

        Assert.Equal(ShardingRefusalKind.IdentityMismatch, refusal.Kind);
        Assert.Equal("slot-2", refusal.ShardId);
        Assert.DoesNotContain(journal.Calls, c => c.StartsWith("create") || c.StartsWith("migrate"));
    }

    [Fact(DisplayName = "a history that skips an earlier version is not a prefix of the plan and is refused")]
    public async Task Skipped_version_is_refused()
    {
        var (table, slots, journal) = await OpenAsync(2);
        slots.State = i => i == 0 ? new ShardSlotState(true, ["v2"]) : ShardSlotState.Absent;

        await Assert.ThrowsAsync<ShardingRefusedException>(() => table.MigrateAsync(Plan()));

        Assert.DoesNotContain(journal.Calls, c => c.StartsWith("migrate"));
    }

    [Fact(DisplayName
        = "a failure on the second slot stops the run: slot 0 stays Applied, slot 1 is Failed, slot 2 NotStarted")]
    public async Task Failure_is_reported_per_slot()
    {
        var (table, slots, journal) = await OpenAsync();
        slots.FailMigrate = i => i == 1 ? new IOException("disk gone") : null;

        var stopped = await Assert.ThrowsAsync<ShardMigrationException>(() => table.MigrateAsync(Plan()));

        Assert.Equal([ShardSlotOutcome.Applied, ShardSlotOutcome.Failed, ShardSlotOutcome.NotStarted],
            stopped.Report.Slots.Select(s => s.Outcome));
        Assert.True(stopped.Report.Slots[1].Created);
        Assert.False(stopped.Report.Slots[2].Created);
        Assert.False(stopped.Report.Complete);
        Assert.IsType<IOException>(stopped.InnerException);
        Assert.DoesNotContain("migrate 2", journal.Calls);
        Assert.DoesNotContain("disk gone", stopped.Message);
    }

    [Fact(DisplayName = "a stopped slot that cannot be read afterwards is Unknown, not assumed unchanged")]
    public async Task Unreadable_stopped_slot_is_unknown()
    {
        var (table, slots, _) = await OpenAsync(2);
        slots.FailMigrate = i => i == 0 ? new IOException("x") : null;
        slots.FailInspectAfter = _ => new IOException("unreadable");

        var stopped = await Assert.ThrowsAsync<ShardMigrationException>(() => table.MigrateAsync(Plan()));

        Assert.Equal(ShardSlotOutcome.Unknown, stopped.Report.Slots[0].Outcome);
        Assert.Equal(ShardSlotOutcome.NotStarted, stopped.Report.Slots[1].Outcome);
    }

    [Fact(DisplayName
        = "a cancellation after the first file stays committed, surfaces as the inner exception and finishes the " +
            "report")]
    public async Task Cancellation_keeps_the_known_progress()
    {
        var (table, slots, _) = await OpenAsync(2);
        slots.FailMigrate = i => i == 1 ? new OperationCanceledException() : null;

        var stopped = await Assert.ThrowsAsync<ShardMigrationException>(() => table.MigrateAsync(Plan()));

        Assert.IsAssignableFrom<OperationCanceledException>(stopped.InnerException);
        Assert.Equal(ShardSlotOutcome.Applied, stopped.Report.Slots[0].Outcome);
        Assert.Equal(ShardSlotOutcome.Failed, stopped.Report.Slots[1].Outcome);
    }

    [Fact(DisplayName = "an already cancelled token starts nothing")]
    public async Task Cancelled_before_start_changes_nothing()
    {
        var (table, _, journal) = await OpenAsync(2);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => table.MigrateAsync(Plan(), cancelled.Token));

        Assert.DoesNotContain(journal.Calls, c => c.StartsWith("create") || c.StartsWith("migrate"));
    }

    public static IEnumerable<object[]> OutOfScope() =>
    [
        [new Node[] { new CreateTable("other_table", NodeList.Create([new ColumnDef("id", new TypeRef(ColumnType.Uuid),
            false, true)])) }],
        [new Node[] { new DropTable("shard_rows") }],
        [new Node[] { new DropColumn("shard_rows", "note") }],
        [new Node[] { new AddColumn("other_table", new ColumnDef("x", new TypeRef(ColumnType.Int32))) }],
        [new Node[] { new RawSql(null, "DELETE FROM shard_rows") }],
    ];

    [Theory(DisplayName
        = "an operation outside the declared table, or a drop, or raw text, is InvalidMigrationPlan before any slot " +
            "is asked")]
    [MemberData(nameof(OutOfScope))]
    public async Task Out_of_scope_plan_is_refused(Node[] operations)
    {
        var (table, _, journal) = await OpenAsync(2);
        var plan = Plan().Then("v3", operations);

        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.MigrateAsync(plan));

        Assert.Equal(ShardingRefusalKind.InvalidMigrationPlan, refusal.Kind);
        Assert.DoesNotContain(journal.Calls, c => c.StartsWith("inspect"));
    }

    [Fact(DisplayName = "a repeated or empty version and an empty plan are InvalidMigrationPlan")]
    public async Task Versions_are_named_and_distinct()
    {
        var (table, _, _) = await OpenAsync(2);
        var twice = Plan().Then("v2", new AddColumn("shard_rows", new ColumnDef("z", new TypeRef(ColumnType.Int32))));

        foreach (var bad in new[] { twice, new ShardMigrationPlan("shard_rows", []), Plan() with { Table = "" } })
            Assert.Equal(ShardingRefusalKind.InvalidMigrationPlan,
                (await Assert.ThrowsAsync<ShardingRefusedException>(() => table.MigrateAsync(bad))).Kind);
    }

    [Fact(DisplayName = "after DisposeAsync the table refuses and the slots are disposed once")]
    public async Task Disposed_table_refuses()
    {
        var (table, _, journal) = await OpenAsync(2);

        await table.DisposeAsync();
        await table.DisposeAsync();

        Assert.Equal(1, journal.Calls.Count(c => c == "dispose"));
        var refusal = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.MigrateAsync(Plan()));
        Assert.Equal(ShardingRefusalKind.Disposed, refusal.Kind);
        Assert.Equal(ShardingRefusalKind.Disposed,
            (await Assert.ThrowsAsync<ShardingRefusedException>(
                () => table.GetAsync(1, Guid.NewGuid()))).Kind);
    }

    [Fact(DisplayName
        = "an empty key and a row whose values disagree with its key reads are InvalidKey before any slot is opened")]
    public async Task Keys_are_checked_before_routing()
    {
        var (table, _, journal) = await OpenAsync(2);

        var empty = await Assert.ThrowsAsync<ShardingRefusedException>(() => table.GetAsync(1, Guid.Empty));
        var insert = await Assert.ThrowsAsync<ShardingRefusedException>(
            () => table.InsertAsync(new ShardRow(Guid.Empty, 1, "n")));
        var other = new ShardRow(Guid.NewGuid(), 2, "n");
        var mismatch = await Assert.ThrowsAsync<ShardingRefusedException>(
            () => table.UpdateAsync(1, other.Id, other));

        Assert.All(new[] { empty, insert, mismatch }, r => Assert.Equal(ShardingRefusalKind.InvalidKey, r.Kind));
        Assert.DoesNotContain(journal.Calls, c => c.StartsWith("inspect") || c.StartsWith("create"));
    }
}
