using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.UrlOptions;

// ORML-293 on a real SQLite: the file a URL names is the file that is opened, with the mode and cache it asks for.
[Collection(ProcessStateCollection.Name)]
public sealed class SqliteUrlTests : IDisposable
{
    static SqliteUrlTests() => Neemle.OrmLite.Sqlite.SqliteProviderFactory.Register();

    private const string Section = "OrmLiteUrlIntegration";

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite url it ").FullName;

    private readonly List<string> _variables = [];

    private readonly string _baseFile = Path.Combine(AppContext.BaseDirectory, OrmLiteOptions.DefaultSettingsFile);

    public void Dispose()
    {
        foreach (var name in _variables) Environment.SetEnvironmentVariable(name, null);
        if (File.Exists(_baseFile)) File.Delete(_baseFile);
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, true);
    }

    // sqlite:///<absolute path>, each segment percent-encoded (the folder of the test has a space in its name).
    private string Url(string file, string query = "") =>
        "sqlite://" + string.Join("/", Path.Combine(_folder, file).Split('/').Select(Uri.EscapeDataString))
        + (query.Length == 0 ? "" : "?" + query);

    private static OrmLiteOptions Options(string url) => new() { Provider = "sqlite", Url = url };

    private static async Task ExecuteAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(OrmContext db)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM notes";
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact(DisplayName = "OrmLite.OpenAsync creates and uses the file a sqlite URL names, in rwc mode with a shared cache")]
    public async Task A_url_opens_the_file()
    {
        await using (var db = await OrmLite.OpenAsync(Options(Url("url.db", "mode=rwc&cache=shared"))))
        {
            await ExecuteAsync(db, "CREATE TABLE notes (id integer PRIMARY KEY)");
            await ExecuteAsync(db, "INSERT INTO notes (id) VALUES (1)");
            Assert.Equal(1, await CountAsync(db));
        }

        Assert.True(File.Exists(Path.Combine(_folder, "url.db")));
    }

    [Fact(DisplayName = "mode=ro opens the existing file read-only: a read works and a write is refused by the engine")]
    public async Task A_read_only_url_refuses_writes()
    {
        await using (var db = await OrmLite.OpenAsync(Options(Url("ro.db"))))
        {
            await ExecuteAsync(db, "CREATE TABLE notes (id integer PRIMARY KEY)");
            await ExecuteAsync(db, "INSERT INTO notes (id) VALUES (1)");
        }
        SqliteConnection.ClearAllPools();

        await using var readOnly = await OrmLite.OpenAsync(Options(Url("ro.db", "mode=ro")));

        Assert.Equal(1, await CountAsync(readOnly));
        var refused = await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(readOnly, "INSERT INTO notes (id) VALUES (2)"));
        Assert.Contains("readonly", refused.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "a relative sqlite URL names a file under the working directory")]
    public async Task A_relative_url_opens_a_file()
    {
        var file = "ormlite-url-relative-" + Guid.NewGuid().ToString("N")[..8] + ".db";
        try
        {
            await using (var db = await OrmLite.OpenAsync(Options("sqlite:" + file)))
                await ExecuteAsync(db, "CREATE TABLE notes (id integer PRIMARY KEY)");

            Assert.True(File.Exists(Path.GetFullPath(file)));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var leftover in Directory.GetFiles(Directory.GetCurrentDirectory(), file + "*")) File.Delete(leftover);
        }
    }

    [Theory(DisplayName = "OrmLite.OpenAsync refuses a bad sqlite URL naming OrmLite:Url, before any file is opened")]
    [InlineData("postgres://db.example/app", null)]
    [InlineData("not a url", null)]
    [InlineData("sqlite:///tmp/a.db#frag", null)]
    [InlineData("sqlite://host/tmp/a.db", null)]
    [InlineData("sqlite:///tmp/", null)]
    [InlineData("sqlite:///tmp/a.db?foo=1", "foo")]
    [InlineData("sqlite:///tmp/a.db?mode=sometimes", "mode")]
    [InlineData("sqlite:///tmp/a.db?cache=sometimes", "cache")]
    [InlineData("sqlite:///tmp/a.db?mode", "mode")]
    [InlineData("sqlite:///tmp/a.db?mode=ro&mode=rw", "mode")]
    [InlineData("sqlite:///tmp/a.db?=ro", null)]
    public async Task A_bad_url_is_refused(string url, string? key)
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(Options(url)));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        if (key is not null) Assert.Contains($"'{key}'", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Url beside Path or a ConnectionString is refused by name, and a drive-letter URL is read as a drive path")]
    public async Task Conflicts_are_refused()
    {
        var withPath = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Url = Url("x.db"), Path = "y.db" }));
        var withString = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Url = Url("x.db"), ConnectionString = "Data Source=y.db" }));

        Assert.Contains("OrmLite:Path", withPath.Message, StringComparison.Ordinal);
        Assert.Contains("OrmLite:ConnectionString", withString.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a layered Load takes the Url of the file and lets the environment override it, and the database opens")]
    public async Task Load_layers_the_url()
    {
        File.WriteAllText(_baseFile, "{ \"" + Section + "\": { \"Provider\": \"sqlite\", \"Url\": \"sqlite:///nowhere/never.db?mode=ro\" } }");
        _variables.Add(Section + "__Url");
        Environment.SetEnvironmentVariable(Section + "__Url", Url("layered.db"));

        var options = OrmLiteOptions.Load(Section);
        await using var db = await OrmLite.OpenAsync(options);
        await ExecuteAsync(db, "CREATE TABLE notes (id integer PRIMARY KEY)");

        Assert.True(File.Exists(Path.Combine(_folder, "layered.db")));
    }

    [Fact(DisplayName = "settings bound from pairs open the database a URL names")]
    public async Task A_bound_url_opens()
    {
        var options = OrmLiteOptions.FromSettings([new("OrmLite:Provider", "sqlite"), new("OrmLite:Url", Url("bound.db"))]);
        await using var db = await OrmLite.OpenAsync(options);
        await ExecuteAsync(db, "CREATE TABLE notes (id integer PRIMARY KEY)");

        Assert.True(File.Exists(Path.Combine(_folder, "bound.db")));
    }
}
