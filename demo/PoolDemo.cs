using System.Data.Common;
using Neemle.OrmLite;
using Npgsql;

namespace OrmLiteDemo;

// What this file shows
//   The typed pool and session settings of OrmLiteOptions (MaxPoolSize, MinPoolSize, ApplicationName,
//   CommandTimeoutSeconds), bound from settings like every other key and applied to the data source the provider creates.
//   Run it with `pool sqlite` (no setup) or `pool postgres` (ORMLITE_GRAPH_POSTGRES names a scratch server, as for the
//   other chapters).
//
// What it prints
//   pool 1  SQLite: CommandTimeoutSeconds is the command timeout of every connection (and so how long a busy database is
//           waited for): 5 seconds.
//   pool 2  SQLite: MaxPoolSize has no meaning there and is refused by name, before the file is opened.
//   pool 1  PostgreSQL: two option sets with different MaxPoolSize get independent pools: the third connection of a pool of
//           two waits, the fifth of a pool of four waits, and the pools do not borrow from each other.
//   pool 2  PostgreSQL: the server reports the ApplicationName that was set.
//   pool 3  PostgreSQL: a value the connection string also carries is refused by name; nothing wins silently.
internal static class PoolDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not ["sqlite" or "postgres"])
        {
            Console.Error.WriteLine("Usage: pool sqlite|postgres");
            return 1;
        }
        var ok = args[0] == "sqlite" ? await SqliteAsync() : await PostgresAsync();
        Console.WriteLine(ok ? "pool chapter ok" : "pool chapter FAILED");
        if (args.Length == 0) Console.WriteLine($"22. pool and timeout options: {(ok ? "ok" : "FAILED")}");
        return ok ? 0 : 1;
    }

    private static OrmLiteOptions Bound(params (string Key, string Value)[] settings) =>
        OrmLiteOptions.FromSettings(settings.Select(s => new KeyValuePair<string, string?>("OrmLite:" + s.Key, s.Value)));

    private static async Task<bool> SqliteAsync()
    {
        Neemle.OrmLite.Sqlite.SqliteProviderFactory.Register();
        var folder = Directory.CreateTempSubdirectory("pool-chapter-").FullName;
        try
        {
            var file = Path.Combine(folder, "pool.db");
            var options = Bound(("Provider", "sqlite"), ("Path", file), ("Pooling", "false"), ("CommandTimeoutSeconds", "5"));
            int busy;
            await using (var db = await OrmLite.OpenAsync(options))
            await using (var connection = await db.DataSource.OpenConnectionAsync())
            {
                busy = connection.CreateCommand().CommandTimeout;
            }
            Console.WriteLine($"pool 1. sqlite: CommandTimeoutSeconds=5 is a command timeout of {busy} s");

            var refused = await RefusalAsync(Bound(("Provider", "sqlite"), ("Path", file), ("MaxPoolSize", "10")));
            Console.WriteLine($"pool 2. sqlite refuses MaxPoolSize: {refused}");
            return busy == 5 && refused.Contains("OrmLite:MaxPoolSize", StringComparison.Ordinal);
        }
        finally { Directory.Delete(folder, true); }
    }

    private static async Task<bool> PostgresAsync()
    {
        Neemle.OrmLite.Postgres.PostgresProviderFactory.Register();
        var server = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ORMLITE_GRAPH_POSTGRES")
            ?? throw new InvalidOperationException("A scratch PostgreSQL server is required"));
        OrmLiteOptions Options(params (string Key, string Value)[] extra) => Bound(
            [("Provider", "postgres"), ("Host", server.Host!), ("Port", server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)),
             ("Username", server.Username!), ("Database", server.Database ?? server.Username!), .. extra]);

        var small = Options(("MaxPoolSize", "2"));
        var large = Options(("MaxPoolSize", "4"));
        await using var smallSource = ProviderRegistry.Resolve(small).CreateDataSource(small, DbLaneKind.Request);
        await using var largeSource = ProviderRegistry.Resolve(large).CreateDataSource(large, DbLaneKind.Request);
        var held = new List<DbConnection>();
        bool independent;
        try
        {
            for (var i = 0; i < 2; i++) held.Add(await smallSource.OpenConnectionAsync());
            for (var i = 0; i < 4; i++) held.Add(await largeSource.OpenConnectionAsync());
            independent = await WaitsAsync(smallSource) && await WaitsAsync(largeSource);
        }
        finally { foreach (var connection in held) await connection.DisposeAsync(); }
        Console.WriteLine($"pool 1. postgres: pools of 2 and 4 are independent and full at their own size: {independent}");

        var named = Options(("ApplicationName", "pool-chapter"), ("CommandTimeoutSeconds", "20"));
        string reported;
        await using (var db = await OrmLite.OpenAsync(named))
        await using (var connection = await db.DataSource.OpenConnectionAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT current_setting('application_name')";
            reported = Convert.ToString(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
        }
        Console.WriteLine($"pool 2. postgres: the server reports application_name '{reported}'");

        var twice = Bound(("Provider", "postgres"), ("ConnectionString", $"Host={server.Host};Port={server.Port};Username={server.Username};Application Name=in-string"),
            ("ApplicationName", "typed"));
        var refused = await RefusalAsync(twice);
        Console.WriteLine($"pool 3. postgres refuses a keyword set twice: {refused}");
        return independent && reported == "pool-chapter" && refused.Contains("OrmLite:ApplicationName", StringComparison.Ordinal);
    }

    // The pool is full: one more open waits for a free connection until the caller gives up.
    private static async Task<bool> WaitsAsync(DbDataSource source)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
        try
        {
            await using var extra = await source.OpenConnectionAsync(cts.Token);
            return false;
        }
        catch (OperationCanceledException) { return true; }
    }

    private static async Task<string> RefusalAsync(OrmLiteOptions options)
    {
        try
        {
            await using var db = await OrmLite.OpenAsync(options);
            return "(opened: not refused)";
        }
        catch (InvalidOperationException refused) { return refused.Message; }
    }
}
