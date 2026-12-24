using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

internal sealed class OnlineBarrier : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;

    private OnlineBarrier(NpgsqlConnection connection) => _connection = connection;

    public static async Task<OnlineBarrier> HoldAsync(string database, string table)
    {
        var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "BEGIN ISOLATION LEVEL REPEATABLE READ; SELECT count(*) FROM " + table, connection);
        await command.ExecuteNonQueryAsync();
        return new OnlineBarrier(connection);
    }

    public async Task ReleaseAsync()
    {
        await using var command = new NpgsqlCommand("COMMIT", _connection);
        await command.ExecuteNonQueryAsync();
    }

    public static async Task UntilAsync(string database, string count, Task run)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (await MigrationRuns.ScalarAsync(connection, count) == 0)
        {
            if (run.IsCompleted)
            {
                await run;
                Assert.Fail("the run ended before the state was observed: " + count);
            }
            Assert.True(DateTime.UtcNow < deadline, "the state was not observed in time: " + count);
            await Task.Delay(50);
        }
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
