using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Behaviour;

namespace Neemle.OrmLite.Tests.SqliteRules;

internal sealed class TempSqlite : IAsyncDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ormlite-sqlite-" + Guid.NewGuid().ToString("N"));

    private TempSqlite()
    {
        Directory.CreateDirectory(_directory);
        BehaveWorld.Register();
    }

    internal string Path_ => System.IO.Path.Combine(_directory, "db.sqlite");

    internal OrmContext Context { get; private set; } = null!;

    internal static async Task<TempSqlite> OpenAsync(Action<OrmLiteOptions>? configure = null, bool schema = true)
    {
        var temp = new TempSqlite();
        SqliteProviderFactory.Register();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = temp.Path_ };
        configure?.Invoke(options);
        temp.Context = await LegacyAdmission.OpenAsync(options);
        if (schema)
        {
            await temp.ExecuteAsync("CREATE TABLE behave_notes (id TEXT PRIMARY KEY, tenant_id TEXT NOT NULL, title TEXT NOT NULL, stars INTEGER NOT NULL, price TEXT COLLATE orm_decimal CHECK (orm_decimal_fits(price, 12, 4)) NULL, stamped_at TEXT NULL, deleted_at TEXT NULL, doc TEXT NULL)");
            await temp.ExecuteAsync("CREATE TABLE behave_counters (id TEXT PRIMARY KEY, n INTEGER NOT NULL)");
        }
        return temp;
    }

    internal async Task<int> ExecuteAsync(string statement)
    {
        await using var connection = await Context.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        return await command.ExecuteNonQueryAsync();
    }

    internal async Task<object?> ScalarAsync(string statement)
    {
        await using var connection = await Context.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        var value = await command.ExecuteScalarAsync();
        return value is DBNull ? null : value;
    }

    internal Query<BehaveNote> Notes(UnitOfWork? work = null)
    {
        var query = new Query<BehaveNote>(Context, BehaveNote.Map);
        return work is null ? query : query.On(work);
    }

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
