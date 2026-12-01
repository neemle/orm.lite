using System.Data.Common;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-131 AC-131-02, the generated-entity forms: OrmExec.InsertEntityAsync/UpdateEntityAsync/DeleteEntityAsync are what
// the generated entity.InsertAsync/UpdateAsync/DeleteAsync call, with and without a caller's connection. Through
// ForReads() every one is refused before the entity hooks run, before the write gate and before any connection opens.
// The advisory session lock and the maintenance surface are refused there for the same reason.
public sealed class ReplicaEntityWriteTests
{
    public ReplicaEntityWriteTests()
    {
        ProviderRegistry.Register(ReplicaFactory.Instance);
        UnitRow.Register();
    }

    private sealed class Hooks : IEntitySubscriber<UnitRow>
    {
        public int Calls { get; private set; }

        public ValueTask BeforeInsertAsync(UnitRow entity) => Note();

        public ValueTask AfterInsertAsync(UnitRow entity) => Note();

        public ValueTask BeforeUpdateAsync(UnitRow entity) => Note();

        public ValueTask AfterUpdateAsync(UnitRow entity) => Note();

        public ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key) => Note();

        public ValueTask AfterDeleteAsync(IReadOnlyList<object?> key) => Note();

        private ValueTask Note()
        {
            Calls++;
            return default;
        }
    }

    private static object?[] Values(UnitRow row) => [row.Id, row.Name];

    private static Task<OrmContext> OpenAsync(DriverSource replica) =>
        OrmLite.OpenAsync(new OrmLiteOptions { Provider = ReplicaFactory.ProviderId, ReplicaDataSource = replica });

    private static Task Write(string write, OrmContext db, DbConnection? connection, UnitRow row)
    {
        var d = UnitRow.Descriptor();
        return (write, connection) switch
        {
            ("insert", null) => OrmExec.InsertEntityAsync(db, d, row, Values),
            ("insert", _) => OrmExec.InsertEntityAsync(db, connection, d, row, Values),
            ("update", null) => OrmExec.UpdateEntityAsync(db, d, row, Values),
            ("update", _) => OrmExec.UpdateEntityAsync(db, connection, d, row, Values),
            ("delete", null) => OrmExec.DeleteEntityAsync(db, d, [row.Id]),
            ("delete", _) => OrmExec.DeleteEntityAsync(db, connection, d, [row.Id]),
            _ => throw new ArgumentOutOfRangeException(nameof(write), write, "unknown entity write"),
        };
    }

    // What the generated DeleteAsync does (EntityWriteEmitter.Delete): the Before hooks, then the delete, then the After
    // hooks of the subscribers whose Before hooks ran. With a connection the delete is the given-connection form.
    private static async Task<int> GeneratedDelete(OrmContext db, DbConnection? connection, UnitRow row)
    {
        object?[] key = [row.Id];
        var hooks = await OrmSubscribers.BeforeDeleteAsync<UnitRow>(db, key);
        var d = UnitRow.Descriptor();
        var rows = connection is null
            ? await OrmExec.DeleteEntityAsync(db, d, key)
            : await OrmExec.DeleteEntityAsync(db, connection, d, key);
        return await OrmSubscribers.AfterDeleteAsync(hooks, key, rows);
    }

    [Theory(DisplayName = "an entity insert, update or delete through ForReads() is refused before any hook, gate or connection, owned or on a given connection")]
    [InlineData("insert", false)]
    [InlineData("insert", true)]
    [InlineData("update", false)]
    [InlineData("update", true)]
    [InlineData("delete", false)]
    [InlineData("delete", true)]
    public async Task Entity_writes_through_reads_are_refused_before_io(string write, bool borrowed)
    {
        var replica = new DriverSource("Host=replica");
        await using var context = await OpenAsync(replica);
        var reads = context.ForReads();
        var hooks = new Hooks();
        reads.Subscribe(hooks);
        var primaryBefore = ReplicaFactory.Instance.Primary.Commands.Count;
        DbConnection? given = borrowed ? new DriverConnection(replica.Log) : null;

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Write(write, reads, given, new UnitRow(Guid.NewGuid(), "x")));

        Assert.Contains("ForReads()", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, hooks.Calls);
        Assert.Equal(0, replica.Log.Opens);
        Assert.Empty(replica.Log.Commands);
        Assert.Equal(primaryBefore, ReplicaFactory.Instance.Primary.Commands.Count);
    }

    [Fact(DisplayName = "the primary context still runs the entity insert, update and delete on the primary, hooks included")]
    public async Task The_primary_runs_entity_writes()
    {
        var replica = new DriverSource("Host=replica");
        await using var context = await OpenAsync(replica);
        var hooks = new Hooks();
        context.Subscribe(hooks);
        var before = ReplicaFactory.Instance.Primary.Commands.Count;
        var row = new UnitRow(Guid.NewGuid(), "x");

        await Write("insert", context, null, row);
        await Write("update", context, null, row);
        await Write("delete", context, null, row);

        var primary = ReplicaFactory.Instance.Primary.Commands.Skip(before).ToList();
        Assert.Contains(primary, c => c.StartsWith("INSERT", StringComparison.Ordinal));
        Assert.Contains(primary, c => c.StartsWith("UPDATE", StringComparison.Ordinal));
        Assert.Contains(primary, c => c.StartsWith("DELETE", StringComparison.Ordinal));
        Assert.Equal(4, hooks.Calls);
        Assert.Empty(replica.Log.Commands);
    }

    [Fact(DisplayName = "the maintenance surface of ForReads() is refused, and the primary context keeps it")]
    public async Task Maintenance_through_reads_is_refused()
    {
        var replica = new DriverSource("Host=replica");
        await using var context = await OpenAsync(replica);

        var refusal = Assert.Throws<InvalidOperationException>(() => context.ForReads().Maintenance);

        Assert.Contains("ForReads()", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, replica.Log.Opens);
        Assert.NotNull(context.Maintenance);
        Assert.Same(context.Maintenance, context.Maintenance);
    }

    [Fact(DisplayName = "an advisory session lock on the replica data source is refused before a connection opens; the primary's is attempted")]
    public async Task Advisory_session_lock_on_the_replica_is_refused()
    {
        var replica = new DriverSource("Host=replica");
        await using var context = await OpenAsync(replica);
        var reads = context.ForReads();
        var primaryBefore = ReplicaFactory.Instance.Primary.Opens;

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AdvisorySessionLocks.TryLeaseAsync(reads.Provider, reads.DataSource, 7, default));

        Assert.Contains("ForReads()", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, replica.Log.Opens);
        Assert.Empty(replica.Log.Commands);

        // The control: the primary's data source is not refused; the double answers the lock with no value, so the
        // call fails on that, after the primary connection opened and the lock statement was sent.
        var control = await Assert.ThrowsAnyAsync<Exception>(
            () => AdvisorySessionLocks.TryLeaseAsync(context.Provider, context.DataSource, 7, default));
        Assert.DoesNotContain("ForReads()", control.Message, StringComparison.Ordinal);
        Assert.Equal(primaryBefore + 1, ReplicaFactory.Instance.Primary.Opens);
    }

    [Theory(DisplayName = "a generated delete through ForReads() is refused before its BeforeDelete hooks run, owned or on a given connection")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_generated_delete_through_reads_runs_no_delete_hook(bool borrowed)
    {
        var replica = new DriverSource("Host=replica");
        await using var context = await OpenAsync(replica);
        var reads = context.ForReads();
        var hooks = new Hooks();
        reads.Subscribe(hooks);
        var primaryBefore = ReplicaFactory.Instance.Primary.Commands.Count;
        DbConnection? given = borrowed ? new DriverConnection(replica.Log) : null;

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => GeneratedDelete(reads, given, new UnitRow(Guid.NewGuid(), "x")));

        Assert.Contains("ForReads()", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, hooks.Calls);
        Assert.Equal(0, replica.Log.Opens);
        Assert.Empty(replica.Log.Commands);
        Assert.Equal(primaryBefore, ReplicaFactory.Instance.Primary.Commands.Count);
    }

    [Fact(DisplayName = "the BeforeDelete entry point of the generated delete refuses through ForReads() before it runs a hook")]
    public async Task The_before_delete_entry_refuses_through_reads()
    {
        var replica = new DriverSource("Host=replica");
        await using var context = await OpenAsync(replica);
        var reads = context.ForReads();
        var hooks = new Hooks();
        reads.Subscribe(hooks);

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await OrmSubscribers.BeforeDeleteAsync<UnitRow>(reads, [Guid.NewGuid()]));

        Assert.Contains("ForReads()", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, hooks.Calls);
    }

    [Fact(DisplayName = "the primary context runs a generated delete on the primary with its BeforeDelete and AfterDelete hooks")]
    public async Task The_primary_runs_generated_delete_hooks()
    {
        var replica = new DriverSource("Host=replica");
        await using var context = await OpenAsync(replica);
        var hooks = new Hooks();
        context.Subscribe(hooks);
        var before = ReplicaFactory.Instance.Primary.Commands.Count;

        await GeneratedDelete(context, null, new UnitRow(Guid.NewGuid(), "x"));

        Assert.Contains(
            ReplicaFactory.Instance.Primary.Commands.Skip(before), c => c.StartsWith("DELETE", StringComparison.Ordinal));
        Assert.Equal(2, hooks.Calls);
        Assert.Empty(replica.Log.Commands);
    }
}
