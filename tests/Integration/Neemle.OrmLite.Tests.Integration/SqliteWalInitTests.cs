using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-154: a new file database opened through OrmLite.OpenAsync is switched to WAL by the provider's initialization.
// The connection that ran the switch must not stay behind in the pool: it made the first TRUNCATE checkpoint report
// busy while another connection held the log open, although nothing was contending.
[Collection(SqlitePoolCollection.Name)]
public sealed class SqliteWalInitTests : IDisposable
{
    private readonly SqliteFiles _files = new();

    [Fact(DisplayName = "the first TRUNCATE checkpoint of a new WAL database completes while another connection holds the log")]
    public async Task First_truncate_checkpoint_is_not_busy()
    {
        SqliteProviderFactory.Register();
        var path = _files.Path("wal.db");
        var raw = "Data Source=" + path + ";Pooling=False";
        await using var context = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = path });
        await using var keeper = new SqliteConnection(raw);
        await keeper.OpenAsync();
        await SqliteFiles.ScalarAsync(keeper, "SELECT count(*) FROM sqlite_master");
        await using (var write = new SqliteConnection(raw))
        {
            await write.OpenAsync();
            await SqliteFiles.ExecAsync(write, "CREATE TABLE t (id INTEGER PRIMARY KEY, v TEXT)");
        }
        for (var i = 0; i < 5; i++)
        {
            await using var write = new SqliteConnection(raw);
            await write.OpenAsync();
            await SqliteFiles.ExecAsync(write, "INSERT INTO t (v) VALUES ('row')");
        }

        await using var checkpoint = await context.DataSource.OpenConnectionAsync();
        await using var command = checkpoint.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
        await using var row = await command.ExecuteReaderAsync();
        Assert.True(await row.ReadAsync());
        Assert.Equal(0L, row.GetInt64(0));
        Assert.Equal("wal", (string?)await SqliteFiles.ScalarAsync(keeper, "PRAGMA journal_mode"));
    }

    public void Dispose() => _files.Dispose();
}
