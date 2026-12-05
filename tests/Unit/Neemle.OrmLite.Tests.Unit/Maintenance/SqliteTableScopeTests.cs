using System.Data.Common;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// ORML-364, ORML-365, ORML-366: SQLite's table-scope guard driven by the doubles, with no engine. The Unit tier
// names no driver type (TierGuardTests), so the driver's exception is recognised by its type name and read by
// reflection.
public sealed class SqliteTableScopeTests
{
    private static IMaintenanceProvider Sqlite => SqliteProvider.Instance;

    private static async Task<(FakeSource Source, DbConnection Connection)> OpenAsync(Func<object?>? scalar = null)
    {
        var source = new FakeSource("ops", new Journal()) { ScopeTransactions = true, Scalar = scalar };
        return (source, await source.OpenConnectionAsync());
    }

    [Fact(DisplayName = "a catalog row opens the guard: the transaction is returned open, the check ran inside it " +
        "once")]
    public async Task A_row_returns_the_open_transaction()
    {
        var (source, connection) = await OpenAsync();
        await using var _ = connection;

        var scope = await Sqlite.BeginTableScopeAsync(connection, Fixtures.Table("a"), 7, default);

        var transaction = Assert.Single(source.Transactions);
        Assert.Same(transaction, scope);
        Assert.False(transaction.Committed);
        Assert.False(transaction.IsDisposed);
        var command = Assert.Single(source.Commands);
        Assert.Same(transaction, command.Transaction);
        Assert.Equal(7, command.CommandTimeout);
        Assert.True(command.IsDisposed);
    }

    [Fact(DisplayName = "the token reaches the check; without a timeout the driver's default stands")]
    public async Task Token_reaches_the_check()
    {
        var (source, connection) = await OpenAsync();
        await using var _ = connection;
        using var cts = new CancellationTokenSource();

        await Sqlite.BeginTableScopeAsync(connection, Fixtures.Table("a"), null, cts.Token);

        var command = Assert.Single(source.Commands);
        Assert.Equal(cts.Token, command.ExecuteToken);
        Assert.False(command.TimeoutSet);
    }

    [Theory(DisplayName = "a quote-bearing, unicode or space-padded name is the parameter's value exactly, " +
        "never part of the text")]
    [InlineData("no\"tes")]
    [InlineData("it's")]
    [InlineData("ünï")]
    [InlineData("tbl ")]
    [InlineData(" tbl")]
    public async Task The_name_is_a_parameter(string name)
    {
        var (source, connection) = await OpenAsync();
        await using var _ = connection;

        await Sqlite.BeginTableScopeAsync(connection, Fixtures.Table(name), null, default);

        var command = Assert.Single(source.Commands);
        Assert.DoesNotContain(name, command.CommandText, StringComparison.Ordinal);
        Assert.Equal(name, Assert.Single(((Doubles.FakeParameterCollection)command.Parameters).Items).Value);
    }

    [Fact(DisplayName = "no catalog row disposes the transaction uncommitted and throws SQLite's no such table, " +
        "code 1")]
    public async Task No_row_is_no_such_table()
    {
        var (source, connection) = await OpenAsync(() => null);
        await using var _ = connection;

        var error = await Assert.ThrowsAnyAsync<Exception>(
            async () => await Sqlite.BeginTableScopeAsync(connection, Fixtures.Table("a"), null, default));

        Assert.Equal("SqliteException", error.GetType().Name);
        Assert.Equal(1, error.GetType().GetProperty("SqliteErrorCode")!.GetValue(error));
        Assert.Equal("SQLite Error 1: 'no such table: main.a'.", error.Message);
        var transaction = Assert.Single(source.Transactions);
        Assert.False(transaction.Committed);
        Assert.True(transaction.IsDisposed);
        Assert.True(transaction.RolledBack);
    }

    [Fact(DisplayName = "a failing check disposes the transaction and rethrows the same instance")]
    public async Task A_failing_check_is_rethrown()
    {
        var failure = new InvalidOperationException("locked");
        var (source, connection) = await OpenAsync();
        await using var _ = connection;
        source.ExecuteFailure = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await Sqlite.BeginTableScopeAsync(connection, Fixtures.Table("a"), null, default));

        Assert.Same(failure, thrown);
        var transaction = Assert.Single(source.Transactions);
        Assert.True(transaction.IsDisposed);
        Assert.False(transaction.Committed);
    }
}
