using System.Globalization;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.PoolOptions;

// The options of the pool tests: the server of ORMLITE_TEST_POSTGRES written as the discrete options, so the typed pool
// options meet the same data-source path an application uses.
internal static class PoolServer
{
    internal const string Variable = "ORMLITE_TEST_POSTGRES";

    internal static bool Configured => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable));

    static PoolServer()
    {
        PostgresProviderFactory.Register();
        SqliteProviderFactory.Register();
    }

    internal static OrmLiteOptions Postgres(Action<OrmLiteOptions>? set = null)
    {
        var server = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(Variable) ?? "Host=127.0.0.1;Port=1;Username=nobody");
        var options = new OrmLiteOptions
        {
            Provider = "postgres",
            Host = server.Host,
            Port = server.Port,
            Username = server.Username,
            Password = server.Password,
            Database = server.Database,
        };
        set?.Invoke(options);
        return options;
    }

    // A server that nothing listens on: an option refused before any connection opens is reported as itself, while a
    // refusal that came too late would surface as a connection failure.
    internal static OrmLiteOptions Unreachable(Action<OrmLiteOptions>? set = null)
    {
        var options = new OrmLiteOptions
        {
            Provider = "postgres", Host = "127.0.0.1", Port = 1, Username = Guid.NewGuid().ToString("N"), Database = "none",
        };
        set?.Invoke(options);
        return options;
    }

    internal static OrmLiteOptions Sqlite(string folder, Action<OrmLiteOptions>? set = null)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = Path.Combine(folder, "pool.db") };
        set?.Invoke(options);
        return options;
    }

    internal static void Set(OrmLiteOptions options, string option, string value)
    {
        switch (option)
        {
            case nameof(OrmLiteOptions.MaxPoolSize): options.MaxPoolSize = int.Parse(value, CultureInfo.InvariantCulture); break;
            case nameof(OrmLiteOptions.MinPoolSize): options.MinPoolSize = int.Parse(value, CultureInfo.InvariantCulture); break;
            case nameof(OrmLiteOptions.CommandTimeoutSeconds): options.CommandTimeoutSeconds = int.Parse(value, CultureInfo.InvariantCulture); break;
            case nameof(OrmLiteOptions.ApplicationName): options.ApplicationName = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(option), option, "not a pool option");
        }
    }
}
