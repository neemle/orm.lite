using System.Data.Common;
using Neemle.OrmLite;
using Npgsql;

namespace OrmLiteDemo;

// What this file shows
//   OrmLiteOptions.Url: the whole connection as one URL, for either provider. Run it with `url sqlite` (no setup) or
//   `url postgres` (ORMLITE_GRAPH_POSTGRES names a scratch server, as for the other chapters).
//
// What it prints
//   url 1  SQLite: a sqlite: URL names the database file and its mode and cache; the file is created and used.
//   url 2  PostgreSQL: a postgres:// URL connects, and the server reports the application_name and schema (search_path)
//          that the URL's query options set.
//   url 3  A URL beside Path (SQLite) or Host (PostgreSQL) is refused, naming both settings.
//   url 4  A query option that is not mapped is refused by name, and the password in the URL is not in the message.
internal static class UrlDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not ["sqlite" or "postgres"])
        {
            Console.Error.WriteLine("Usage: url sqlite|postgres");
            return 1;
        }
        var ok = args[0] == "sqlite" ? await SqliteAsync() : await PostgresAsync();
        Console.WriteLine(ok ? "url chapter ok" : "url chapter FAILED");
        Console.WriteLine($"23. connection URLs: {(ok ? "ok" : "FAILED")}");
        return ok ? 0 : 1;
    }

    private static async Task<bool> SqliteAsync()
    {
        Neemle.OrmLite.Sqlite.SqliteProviderFactory.Register();
        var folder = Directory.CreateTempSubdirectory("url-chapter-").FullName;
        try
        {
            var file = Path.Combine(folder, "url.db");
            var url = "sqlite://" + string.Join("/", file.Split('/').Select(Uri.EscapeDataString)) + "?mode=rwc&cache=shared";
            var options = Options("sqlite", url);
            options.Pooling = false;
            await using (var db = await OrmLite.OpenAsync(options))
                await ExecuteAsync(db, "CREATE TABLE notes (id integer PRIMARY KEY)");
            Console.WriteLine($"url 1. sqlite: the URL named the file, created: {File.Exists(file)}");

            var both = await RefusalAsync(new OrmLiteOptions { Provider = "sqlite", Url = url, Path = "other.db" });
            Console.WriteLine($"url 3. sqlite refuses a Url beside Path: {both}");
            var unmapped = await RefusalAsync(Options("sqlite", url + "&journal=wal"));
            Console.WriteLine($"url 4. sqlite refuses an unmapped query option: {unmapped}");
            return File.Exists(file) && both.Contains("OrmLite:Path", StringComparison.Ordinal)
                && unmapped.Contains("'journal'", StringComparison.Ordinal);
        }
        finally { Directory.Delete(folder, true); }
    }

    private static async Task<bool> PostgresAsync()
    {
        Neemle.OrmLite.Postgres.PostgresProviderFactory.Register();
        var server = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ORMLITE_GRAPH_POSTGRES")
            ?? throw new InvalidOperationException("A scratch PostgreSQL server is required"));
        var user = Uri.EscapeDataString(server.Username!);
        var root = $"postgres://{user}@{server.Host}:{server.Port}/{Uri.EscapeDataString(server.Database ?? server.Username!)}";
        string application, searchPath;
        await using (var db = await OrmLite.OpenAsync(Options("postgres", root + "?application_name=url-chapter&schema=demo_urls&sslmode=disable")))
        {
            application = await ScalarAsync(db, "SELECT current_setting('application_name')");
            searchPath = await ScalarAsync(db, "SELECT current_setting('search_path')");
        }
        Console.WriteLine($"url 2. postgres: application_name '{application}', search_path '{searchPath}'");

        var both = await RefusalAsync(new OrmLiteOptions { Provider = "postgres", Url = root, Host = "other" });
        Console.WriteLine($"url 3. postgres refuses a Url beside Host: {both}");
        var key = Guid.NewGuid().ToString("N");
        var password = Uri.EscapeDataString(key + "/" + key);
        var option = "q" + Guid.NewGuid().ToString("N")[..8];
        var secret = root.Insert(root.IndexOf('@'), ":" + password) + "?" + option + "=" + option;
        var unmapped = await RefusalAsync(Options("postgres", secret));
        Console.WriteLine($"url 4. postgres refuses an unmapped query option: {unmapped}");
        return application == "url-chapter" && searchPath == "demo_urls" && both.Contains("OrmLite:Host", StringComparison.Ordinal)
            && unmapped.Contains($"'{option}'", StringComparison.Ordinal) && !unmapped.Contains(key, StringComparison.Ordinal);
    }

    private static OrmLiteOptions Options(string provider, string url) => new() { Provider = provider, Url = url };

    private static async Task<string> RefusalAsync(OrmLiteOptions options)
    {
        try
        {
            await using var db = await OrmLite.OpenAsync(options);
            return "(opened: not refused)";
        }
        catch (InvalidOperationException refused) { return refused.Message; }
    }

    private static async Task ExecuteAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> ScalarAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }
}
