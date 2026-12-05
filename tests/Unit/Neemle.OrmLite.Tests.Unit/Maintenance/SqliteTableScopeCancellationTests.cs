using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// Provenance (ORML-365, FULL, round 1, finding B-5): the caller's token reaches the begin of the guard, so a token
// cancelled before it opens opens no transaction and runs no command.
public sealed class SqliteTableScopeCancellationTests
{
    [Fact(DisplayName = "a token cancelled before the guard opens opens no transaction and runs no command")]
    public async Task A_cancelled_token_opens_nothing()
    {
        var source = new FakeSource("ops", new Journal()) { ScopeTransactions = true };
        await using var connection = await source.OpenConnectionAsync();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        IMaintenanceProvider sqlite = SqliteProvider.Instance;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await sqlite.BeginTableScopeAsync(connection, Fixtures.Table("a"), null, cts.Token));

        Assert.Empty(source.Transactions);
        Assert.Empty(source.Commands);
    }
}
