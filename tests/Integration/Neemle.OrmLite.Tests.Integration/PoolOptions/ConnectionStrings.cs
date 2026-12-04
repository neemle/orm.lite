using System.Data.Common;

namespace Neemle.OrmLite.Tests.Integration.PoolOptions;

// Reads what a provider factory put into the data source it created, through the public DbDataSource contract only:
// the Unit tier references no driver type, so the connection string is the observable.
internal static class ConnectionStrings
{
    internal static string? Read(DbDataSource source, string keyword)
    {
        var parsed = new DbConnectionStringBuilder { ConnectionString = source.ConnectionString };
        return parsed.TryGetValue(keyword, out var value) ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    internal static bool Carries(DbDataSource source, string keyword) =>
        new DbConnectionStringBuilder { ConnectionString = source.ConnectionString }.ContainsKey(keyword);

    // Settings as the host would hand them over, bound by the same code path as appsettings.json and the environment.
    internal static OrmLiteOptions Bound(params (string Key, string? Value)[] settings) =>
        OrmLiteOptions.FromSettings(settings.Select(s => new KeyValuePair<string, string?>("OrmLite:" + s.Key, s.Value)));

    // Sets one typed pool option by its name, so a theory row can name the option it expects the refusal to name.
    internal static void Set(OrmLiteOptions options, string option, string value)
    {
        switch (option)
        {
            case nameof(OrmLiteOptions.MaxPoolSize): options.MaxPoolSize = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture); break;
            case nameof(OrmLiteOptions.MinPoolSize): options.MinPoolSize = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture); break;
            case nameof(OrmLiteOptions.CommandTimeoutSeconds): options.CommandTimeoutSeconds = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture); break;
            case nameof(OrmLiteOptions.ApplicationName): options.ApplicationName = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(option), option, "not a pool option");
        }
    }
}
