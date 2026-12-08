using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-419: CommitAsync asks the provider whether the unit's transaction is still committable. PostgreSQL asks the server
// of an Npgsql connection (the Integration tier proves that against a real server); a connection of another kind, and a
// provider that does not override the hook, are asked nothing and keep committing.
public sealed class UnitCommitProbeTests
{
    private static async Task<(UnitOfWork Unit, DriverSource Source)> BeginAsync(ISqlProvider provider)
    {
        var source = new DriverSource("Host=fake");
        return (await UnitOfWork.BeginAsync(new OrmContext(source, provider)), source);
    }

    [Fact(DisplayName = "ORML-419 a PostgreSQL unit on a connection that is not an Npgsql connection is asked nothing and commits")]
    public async Task A_foreign_connection_is_not_probed()
    {
        var (unit, source) = await BeginAsync(PostgresProvider.Instance);

        await unit.CommitAsync();

        Assert.True(unit.Committed);
        Assert.Empty(source.Log.Commands);
        await unit.DisposeAsync();
    }

    [Fact(DisplayName = "ORML-419 a provider that keeps the default hook is asked nothing and commits")]
    public async Task A_provider_without_the_hook_commits_without_a_probe()
    {
        var (unit, source) = await BeginAsync(new ThirdProvider());

        await unit.CommitAsync();

        Assert.True(unit.Committed);
        Assert.Empty(source.Log.Commands);
        await unit.DisposeAsync();
    }

    [Fact(DisplayName = "ORML-419 the refusal names the provider and carries the driver's exception")]
    public void The_refusal_names_the_provider_and_keeps_the_cause()
    {
        var cause = new InvalidOperationException("driver");

        var refusal = new TransactionAbortedException("postgres", cause);

        Assert.Equal("postgres", refusal.Provider);
        Assert.Same(cause, refusal.InnerException);
        Assert.Contains("postgres", refusal.Message, StringComparison.Ordinal);
        Assert.Null(new TransactionAbortedException("postgres").InnerException);
    }
}
