using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.PoolOptions;

// ORML-275 on a real SQLite: the one option the driver defines is applied to real connections, and the options with no
// meaning on SQLite are refused by name before any file is opened.
[Collection(ProcessStateCollection.Name)]
public sealed class SqlitePoolOptionsTests : IDisposable
{
    private const string Section = "OrmLitePoolIntegration";

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-pool-it-").FullName;

    private readonly List<string> _variables = [];

    private readonly string _baseFile = Path.Combine(AppContext.BaseDirectory, OrmLiteOptions.DefaultSettingsFile);

    public void Dispose()
    {
        foreach (var name in _variables) Environment.SetEnvironmentVariable(name, null);
        if (File.Exists(_baseFile)) File.Delete(_baseFile);
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, true);
    }

    // What the driver's own contract says a Default Timeout is: the CommandTimeout every command of the connection starts
    // with (the driver retries a busy database in managed code for that long, so PRAGMA busy_timeout stays 0). The
    // provider's writer gate waits as long.
    private static async Task<(int Command, TimeSpan Gate)> WaitsAsync(OrmContext db)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        return (command.CommandTimeout, ((Neemle.OrmLite.Sqlite.SqliteProvider)db.Provider).BusyTimeout);
    }

    [Fact(DisplayName = "CommandTimeoutSeconds is the command timeout of the real connections and the wait of the provider")]
    public async Task The_command_timeout_reaches_the_connections()
    {
        await using var db = await OrmLite.OpenAsync(PoolServer.Sqlite(_folder, o => o.CommandTimeoutSeconds = 3));

        Assert.Equal((3, TimeSpan.FromSeconds(3)), await WaitsAsync(db));
    }

    [Fact(DisplayName = "with no typed pool option the real connections keep the thirty second default")]
    public async Task Without_typed_options_the_default_stands()
    {
        await using var db = await OrmLite.OpenAsync(PoolServer.Sqlite(_folder));

        Assert.Equal((30, TimeSpan.FromSeconds(30)), await WaitsAsync(db));
    }

    [Fact(DisplayName = "settings bound from pairs open a real database with the command timeout they carry")]
    public async Task Bound_settings_open_a_database()
    {
        var options = OrmLiteOptions.FromSettings(
        [
            new("OrmLite:Provider", "sqlite"), new("OrmLite:Path", Path.Combine(_folder, "bound.db")), new("OrmLite:CommandTimeoutSeconds", "4"),
        ]);
        await using var db = await OrmLite.OpenAsync(options);

        Assert.Equal((4, TimeSpan.FromSeconds(4)), await WaitsAsync(db));
    }

    [Fact(DisplayName = "a layered Load takes a pool setting from the file and lets the environment override another, and the database opens with the result")]
    public async Task Load_layers_the_pool_settings()
    {
        File.WriteAllText(_baseFile, "{ \"" + Section + "\": { \"Provider\": \"sqlite\", \"Path\": \"" + Path.Combine(_folder, "layered.db").Replace("\\", "\\\\") + "\", \"CommandTimeoutSeconds\": 9, \"MinPoolSize\": 2 } }");
        _variables.Add(Section + "__CommandTimeoutSeconds");
        Environment.SetEnvironmentVariable(Section + "__CommandTimeoutSeconds", "5");
        _variables.Add(Section + "__ApplicationName");
        Environment.SetEnvironmentVariable(Section + "__ApplicationName", "layered");

        var options = OrmLiteOptions.Load(Section);

        Assert.Equal(5, options.CommandTimeoutSeconds);
        Assert.Equal(2, options.MinPoolSize);
        Assert.Equal("layered", options.ApplicationName);
        options.MinPoolSize = null;
        options.ApplicationName = null;
        await using var db = await OrmLite.OpenAsync(options);
        Assert.Equal((5, TimeSpan.FromSeconds(5)), await WaitsAsync(db));
    }

    [Theory(DisplayName = "an option with no meaning on SQLite is refused by name when the database is opened")]
    [InlineData("MaxPoolSize", "5")]
    [InlineData("MinPoolSize", "1")]
    [InlineData("ApplicationName", "billing-api")]
    public async Task A_pool_option_is_refused(string option, string value)
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(PoolServer.Sqlite(_folder, o => PoolServer.Set(o, option, value))));

        Assert.Equal($"OrmLite:{option} does not apply to provider 'sqlite'; remove it.", refused.Message);
        Assert.False(File.Exists(Path.Combine(_folder, "pool.db")));
    }

    [Theory(DisplayName = "CommandTimeoutSeconds is refused naming the option when below one, beside BusyTimeoutSeconds, or beside a timeout of the connection string")]
    [InlineData(0, null, null)]
    [InlineData(-2, null, null)]
    [InlineData(5, 6, null)]
    [InlineData(5, null, "Data Source=pool-conflict.db;Default Timeout=9")]
    public async Task A_timeout_conflict_is_refused(int seconds, int? busy, string? connectionString)
    {
        var options = PoolServer.Sqlite(_folder, o =>
        {
            o.CommandTimeoutSeconds = seconds;
            o.BusyTimeoutSeconds = busy;
            if (connectionString is not null) { o.ConnectionString = connectionString; o.Path = null; }
        });

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(options));

        Assert.Contains("OrmLite:CommandTimeoutSeconds", refused.Message, StringComparison.Ordinal);
    }
}
