using System.Data.Common;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-362: a timeout a caller assigned to a command of the SQLite connection is theirs, whatever the order of the
// assignments; only the commands the driver makes itself for a transaction take the connection's lock wait.
public sealed class SqliteCommandTimeoutTests
{
    private const int ConnectionDefault = 30;

    private static DbConnection Connection() =>
        SqliteProviderFactory.Instance.CreateDataSource(
            new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=:memory:" },
            DbLaneKind.Request).CreateConnection();

    [Theory(DisplayName = "a timeout assigned before the text of BEGIN, COMMIT, END or ROLLBACK is kept, 0 included")]
    [InlineData("BEGIN", 5)]
    [InlineData("COMMIT", 5)]
    [InlineData("END", 5)]
    [InlineData("ROLLBACK", 5)]
    [InlineData("begin immediate", 5)]
    [InlineData("  rollback to sp", 5)]
    [InlineData("\n End Transaction", 5)]
    [InlineData("COMMIT", 0)]
    [InlineData("BEGIN IMMEDIATE", 0)]
    [InlineData("ROLLBACK", 45)]
    public void An_explicit_timeout_before_the_text_is_kept(string text, int timeout)
    {
        using var connection = Connection();
        using var command = connection.CreateCommand();

        command.CommandTimeout = timeout;
        command.CommandText = text;

        Assert.Equal(timeout, command.CommandTimeout);
    }

    [Theory(DisplayName = "an explicit timeout assigned after the text is kept as it always was")]
    [InlineData("COMMIT", 5)]
    [InlineData("begin immediate", 0)]
    [InlineData("SELECT 1", 7)]
    public void An_explicit_timeout_after_the_text_is_kept(string text, int timeout)
    {
        using var connection = Connection();
        using var command = connection.CreateCommand();

        command.CommandText = text;
        command.CommandTimeout = timeout;

        Assert.Equal(timeout, command.CommandTimeout);
    }

    [Theory(DisplayName = "with no timeout assigned every text, transaction control too, waits the connection's wait")]
    [InlineData("BEGIN")]
    [InlineData("commit")]
    [InlineData("SELECT 1")]
    public void With_no_explicit_timeout_the_connection_wait_applies(string text)
    {
        using var connection = Connection();
        using var command = connection.CreateCommand();

        command.CommandText = text;

        Assert.Equal(ConnectionDefault, command.CommandTimeout);
    }

    // The lock wait and the starting wait differ here (3 and 9), as inside a migration unit that declares a lock
    // timeout and a longer statement timeout, so a verb the rule does not know reads 9 and one it knows reads 3.
    private static OrmSqliteCommand InUnit(DbConnection connection) =>
        new() { Connection = (OrmSqliteConnection)connection, LockWait = 3, InitialTimeout = 9 };

    [Theory(DisplayName = "each of BEGIN, COMMIT, END and ROLLBACK, in any case, takes the lock wait")]
    [InlineData("BEGIN")]
    [InlineData("BEGIN IMMEDIATE")]
    [InlineData("COMMIT")]
    [InlineData("commit")]
    [InlineData("END")]
    [InlineData(" End Transaction")]
    [InlineData("ROLLBACK")]
    [InlineData("\tRollback To sp")]
    public void Each_transaction_verb_takes_the_lock_wait(string text)
    {
        using var connection = Connection();
        using var command = InUnit(connection);

        command.CommandText = text;

        Assert.Equal(3, command.CommandTimeout);
    }

    [Theory(DisplayName = "text not starting with one of the four words keeps the starting wait")]
    [InlineData("SELECT 1")]
    [InlineData("BEGINNING")]
    [InlineData("COMMITTED")]
    [InlineData("ENDING")]
    [InlineData("SAVEPOINT sp")]
    [InlineData("")]
    public void Other_text_keeps_the_starting_wait(string text)
    {
        using var connection = Connection();
        using var command = InUnit(connection);

        command.CommandText = text;

        Assert.Equal(9, command.CommandTimeout);
    }
}
