using System.Data;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-129: UnitOfWork.BeginAsync(context, level) hands the level to the driver; a level the provider does not run
// natively is refused with CapabilityNotSupportedException before any connection opens.
public sealed class IsolationTests
{
    private static (OrmContext Context, FakeSource Source) Context(ISqlProvider provider)
    {
        var source = new FakeSource("Host=fake");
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
    [InlineData("postgres", IsolationLevel.ReadUncommitted, Capability.IsolationReadUncommitted)]
    [InlineData("postgres", IsolationLevel.Snapshot, Capability.IsolationSnapshot)]
    [InlineData("sqlite", IsolationLevel.ReadUncommitted, Capability.IsolationReadUncommitted)]
    [InlineData("sqlite", IsolationLevel.ReadCommitted, Capability.IsolationReadCommitted)]
    [InlineData("sqlite", IsolationLevel.RepeatableRead, Capability.IsolationRepeatableRead)]
    [InlineData("sqlite", IsolationLevel.Snapshot, Capability.IsolationSnapshot)]
    public async Task Unsupported_levels_are_refused_before_io(string provider, IsolationLevel level, Capability expected)
    {
        var (context, source) = Context(provider == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => UnitOfWork.BeginAsync(context, level));

        Assert.Equal(expected, refusal.Capability);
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

    [Fact(DisplayName = "the capability tables state the isolation levels each engine runs as itself")]
    public void Capability_tables()
    {
        Assert.Equal(
            [Support.None, Support.Native, Support.Native, Support.Native, Support.None],
            Levels(PostgresProvider.Instance));
        Assert.Equal(
            [Support.None, Support.None, Support.None, Support.Native, Support.None],
            Levels(SqliteProvider.Instance));
    }

    [Fact(DisplayName = "SQLite takes its writer gate and hands a Serializable level to its own connection type")]
    public async Task Sqlite_begin_with_a_level_hands_it_to_its_connection()
    {
        var source = new FakeSource("Data Source=" + Path.Combine(Path.GetTempPath(), "never-opened-" + Guid.NewGuid().ToString("N") + ".db"));
        var foreign = new FakeConnection(source.Log);

        await Assert.ThrowsAsync<InvalidCastException>(() =>
            SqliteProvider.Instance.BeginTransactionAsync(foreign, source, IsolationLevel.Serializable).AsTask());
        await Assert.ThrowsAsync<InvalidCastException>(() =>
            SqliteProvider.Instance.BeginTransactionAsync(foreign, source).AsTask());

        Assert.Empty(source.Log.Begun);
    }

    private static Support[] Levels(ISqlProvider provider) =>
    [
        provider.Capabilities.Of(Capability.IsolationReadUncommitted),
        provider.Capabilities.Of(Capability.IsolationReadCommitted),
        provider.Capabilities.Of(Capability.IsolationRepeatableRead),
        provider.Capabilities.Of(Capability.IsolationSerializable),
        provider.Capabilities.Of(Capability.IsolationSnapshot),
    ];
}
