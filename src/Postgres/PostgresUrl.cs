using System.Globalization;
using Neemle.OrmLite.Sql;
using Npgsql;

namespace Neemle.OrmLite.Postgres;

// OrmLite:Url for provider 'postgres': postgres://user:password@host:port/database?option=value. The parts and the
// query options land on the driver builder the factory merges the other options into, and every query option is
// mapped here or refused by name. A message names OrmLite:Url and a query key, never the URL, the user, the password
// or a value that was not understood.
internal static class PostgresUrl
{
    private const string Option = "OrmLite:Url";

    private static readonly Dictionary<string, SslMode> SslModes = new(StringComparer.Ordinal)
    {
        ["disable"] = SslMode.Disable, ["allow"] = SslMode.Allow, ["prefer"] = SslMode.Prefer,
        ["require"] = SslMode.Require, ["verify-ca"] = SslMode.VerifyCA, ["verify-full"] = SslMode.VerifyFull,
    };

    private static readonly Dictionary<string, Action<NpgsqlConnectionStringBuilder, string, string>> Mapped =
        new(StringComparer.Ordinal)
        {
            ["sslmode"] = (b, key, v) => b.SslMode = SslModes.TryGetValue(v, out var mode)
                ? mode
                : throw new InvalidOperationException(
                    $"{Option} query option '{key}' is not one of {string.Join(", ", SslModes.Keys)}."),
            ["schema"] = (b, _, v) => b.SearchPath = v,
            ["application_name"] = (b, _, v) => b.ApplicationName = v,
            ["max_pool_size"] = (b, key, v) => b.MaxPoolSize = Whole(key, v, 1),
            ["min_pool_size"] = (b, key, v) => b.MinPoolSize = Whole(key, v, 0),
            ["command_timeout"] = (b, key, v) => b.CommandTimeout = Whole(key, v, 0),
        };

    internal static NpgsqlConnectionStringBuilder Parse(string url)
    {
        var text = url.Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("postgres" or "postgresql") || uri.Fragment.Length > 0)
            throw new InvalidOperationException(
                $"{Option} is not a postgres URL: use postgres://user:password@host:port/database?option=value "
                + "(scheme postgres or postgresql, no fragment).");
        var builder = new NpgsqlConnectionStringBuilder();
        if (uri.Host.Length > 0) builder.Host = uri.DnsSafeHost;
        if (uri.Port > 0) builder.Port = uri.Port;
        var (user, password) = Credentials(uri.UserInfo);
        if (user.Length > 0) builder.Username = user;
        if (password is not null) builder.Password = password;
        // The '@' that ends a userinfo lies after the first '/', so a password tail read as the path still holds it.
        if (uri.AbsolutePath.Contains('@', StringComparison.Ordinal) || WrittenPathHoldsAt(text))
            throw new InvalidOperationException(
                $"{Option} has an @ in its database name; a user or password containing / or @ must be "
                + "percent-encoded (%2F, %40), as must an @ in a database name.");
        var database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (database.Contains('/', StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"{Option} names a database with a slash in it; give one database name.");
        if (database.Length > 0) builder.Database = database;
        foreach (var (key, value) in UrlSettings.Pairs(uri.Query, Option))
            Apply(builder, key, value);
        return builder;
    }

    private static bool WrittenPathHoldsAt(string url)
    {
        var query = url.IndexOf('?', StringComparison.Ordinal);
        var written = (query < 0 ? url : url[..query]).Replace('\\', '/');
        var authority = written.IndexOf("://", StringComparison.Ordinal);
        var path = authority < 0 ? -1 : written.IndexOf('/', authority + 3);
        return path >= 0 && written.IndexOf('@', path) >= 0;
    }

    private static (string User, string? Password) Credentials(string info)
    {
        var colon = info.IndexOf(':', StringComparison.Ordinal);
        return colon < 0
            ? (Uri.UnescapeDataString(info), null)
            : (Uri.UnescapeDataString(info[..colon]), Uri.UnescapeDataString(info[(colon + 1)..]));
    }

    private static void Apply(NpgsqlConnectionStringBuilder builder, string key, string value)
    {
        if (!Mapped.TryGetValue(key, out var map))
            throw new InvalidOperationException(
                $"{Option} carries the query option '{key}', which is not mapped; the options are "
                + $"{string.Join(", ", Mapped.Keys)}.");
        map(builder, key, value);
    }

    private static int Whole(string key, string value, int least) =>
        !value.Contains('\0', StringComparison.Ordinal)
        && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= least
            ? parsed
            : throw new InvalidOperationException(
                $"{Option} query option '{key}' is not a whole number of at least {least}.");
}
