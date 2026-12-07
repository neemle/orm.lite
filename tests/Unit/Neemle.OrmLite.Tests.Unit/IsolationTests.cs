using System.Data;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-129: UnitOfWork.BeginAsync(context, level) hands the level to the driver; a level the provider does not run
// natively is refused with CapabilityNotSupportedException before any connection opens.
public sealed class IsolationTests
{
    private static (OrmContext Context, DriverSource Source) Context(ISqlProvider provider)
    {
        var source = new DriverSource("Host=fake");
        return (new OrmContext(source, provider), source);
    }

    [Theory(DisplayName = "PostgreSQL begins ReadCommitted, RepeatableRead and Serializable with exactly that level")]
    [InlineData(IsolationLevel.ReadCommitted)]
    [InlineData(IsolationLevel.RepeatableRead)]
    [InlineData(IsolationLevel.Serializable)]
    public async Task Postgres_levels_reach_the_driver(IsolationLevel level)
    {
        var (context, source) = Context(PostgresProvider.Instance);

        await using (var unit = await UnitOfWork.BeginAsync(context, level))
        {
            Assert.Equal(level, unit.Transaction.IsolationLevel);
            await unit.CommitAsync();
            Assert.True(unit.Committed);
        }

        Assert.Equal([level], source.Log.Begun);
    }

    [Fact(DisplayName = "BeginAsync without a level keeps the driver's default begin")]
    public async Task No_level_is_the_default_begin()
    {
        var (context, source) = Context(PostgresProvider.Instance);

        await using (var unit = await UnitOfWork.BeginAsync(context))
            Assert.False(unit.Committed);

        Assert.Equal([IsolationLevel.Unspecified], source.Log.Begun);
    }

    [Theory(DisplayName = "a level the provider would run as another level is refused before any connection opens")]
    [InlineData("postgres", IsolationLevel.ReadUncommitted)]
    [InlineData("postgres", IsolationLevel.Snapshot)]
    [InlineData("sqlite", IsolationLevel.ReadUncommitted)]
    [InlineData("sqlite", IsolationLevel.ReadCommitted)]
    [InlineData("sqlite", IsolationLevel.RepeatableRead)]
    [InlineData("sqlite", IsolationLevel.Snapshot)]
    public async Task Unsupported_levels_are_refused_before_io(string provider, IsolationLevel level)
    {
        var (context, source) = Context(provider == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => UnitOfWork.BeginAsync(context, level));

        Assert.Equal(Capability.TransactionIsolation, refusal.Capability);
        Assert.Equal(provider, refusal.Provider);
        Assert.Contains(level.ToString(), refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.Log.Created);
    }

    [Theory(DisplayName = "Unspecified, Chaos and an undefined value are not levels to begin with")]
    [InlineData(IsolationLevel.Unspecified)]
    [InlineData(IsolationLevel.Chaos)]
    [InlineData((IsolationLevel)12345)]
    public async Task Invalid_levels_are_refused_before_io(IsolationLevel level)
    {
        var (context, source) = Context(PostgresProvider.Instance);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => UnitOfWork.BeginAsync(context, level));

        Assert.Equal(0, source.Log.Created);
    }

    [Fact(DisplayName = "a null context is refused")]
    public async Task Null_context_is_refused() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => UnitOfWork.BeginAsync(null!, IsolationLevel.Serializable));

    [Fact(DisplayName = "each engine lists the isolation levels it runs as themselves, and both state the capability")]
    public void Level_lists()
    {
        Assert.Equal([IsolationLevel.ReadCommitted, IsolationLevel.RepeatableRead, IsolationLevel.Serializable],
            PostgresProvider.Instance.IsolationLevels);
        Assert.Equal([IsolationLevel.Serializable], SqliteProvider.Instance.IsolationLevels);
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.TransactionIsolation));
        Assert.Equal(Support.Native, SqliteProvider.Instance.Capabilities.Of(Capability.TransactionIsolation));
    }

    [Fact(DisplayName = "a provider that lists no levels leaves every level to its driver")]
    public async Task A_third_provider_passes_every_level_through()
    {
        var (context, source) = Context(new ThirdProvider());

        await using (var unit = await UnitOfWork.BeginAsync(context, IsolationLevel.Snapshot))
            await unit.CommitAsync();

        Assert.Equal([IsolationLevel.Snapshot], source.Log.Begun);
    }

    [Fact(DisplayName = "SQLite takes its writer gate and hands a Serializable level to its own connection type")]
    public async Task Sqlite_begin_with_a_level_hands_it_to_its_connection()
    {
        var source = new DriverSource("Data Source=" + Path.Combine(Path.GetTempPath(), "never-opened-" + Guid.NewGuid().ToString("N") + ".db"));
        var foreign = new DriverConnection(source.Log);

        await Assert.ThrowsAsync<InvalidCastException>(() =>
            SqliteProvider.Instance.BeginTransactionAsync(foreign, source, IsolationLevel.Serializable).AsTask());
        await Assert.ThrowsAsync<InvalidCastException>(() =>
            SqliteProvider.Instance.BeginTransactionAsync(foreign, source).AsTask());

        Assert.Empty(source.Log.Begun);
    }

    [Fact(DisplayName = "a provider that states TransactionIsolation=None is refused before any connection opens")]
    public async Task A_provider_without_the_capability_is_refused_before_io()
    {
        var (context, source) = Context(new NoIsolationProvider());

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            UnitOfWork.BeginAsync(context, IsolationLevel.Serializable));

        Assert.Equal(Capability.TransactionIsolation, refusal.Capability);
        Assert.Equal("no-isolation", refusal.Provider);
        Assert.Equal(0, source.Log.Created);
        Assert.Empty(source.Log.Begun);
    }
}

// A provider that states TransactionIsolation=None and keeps the default level list of ISqlProvider.
internal sealed class NoIsolationProvider : ISqlProvider
{
    public string Id => "no-isolation";

    public CapabilitySet Capabilities { get; } =
        TestCapabilities.All(Support.Native).With(Capability.TransactionIsolation, Support.None);

    public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

    public Task StampActorAsync(System.Data.Common.DbConnection connection, DbActorValue actor, CancellationToken ct) =>
        Task.CompletedTask;
}

// A provider that overrides nothing of the transaction surface: the default port.
internal sealed class ThirdProvider : ISqlProvider
{
    public string Id => "third";

    public CapabilitySet Capabilities { get; } = TestCapabilities.All(Support.Native);

    public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

    public Task StampActorAsync(System.Data.Common.DbConnection connection, DbActorValue actor, CancellationToken ct) =>
        Task.CompletedTask;
}
