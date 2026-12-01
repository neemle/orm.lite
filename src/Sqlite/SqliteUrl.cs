using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

// OrmLite:Url for provider 'sqlite': sqlite:relative.db, sqlite:///absolute/path.db or sqlite:///C:/drive/path.db,
// with the query options mode (ro, rw, rwc, memory) and cache (shared, private, default). Every other query option,
// and a host, is refused by name; a message names OrmLite:Url and a query key, never the URL.
internal static class SqliteUrl
{
    private const string Option = "OrmLite:Url";

    private static readonly Dictionary<string, SqliteOpenMode> Modes = new(StringComparer.Ordinal)
    {
        ["ro"] = SqliteOpenMode.ReadOnly, ["rw"] = SqliteOpenMode.ReadWrite,
        ["rwc"] = SqliteOpenMode.ReadWriteCreate, ["memory"] = SqliteOpenMode.Memory,
    };

    private static readonly Dictionary<string, SqliteCacheMode> Caches = new(StringComparer.Ordinal)
    {
        ["shared"] = SqliteCacheMode.Shared, ["private"] = SqliteCacheMode.Private,
        ["default"] = SqliteCacheMode.Default,
    };

    internal static SqliteConnectionStringBuilder Parse(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != "sqlite" || uri.Fragment.Length > 0)
            throw new InvalidOperationException(
                $"{Option} is not a sqlite URL: use sqlite:file.db, sqlite:///path/file.db or "
                + "sqlite:///C:/path/file.db with ?mode= and ?cache= (no fragment).");
        if (uri.Host.Length > 0)
            throw new InvalidOperationException(
                $"{Option} has a host, and a sqlite URL names a file: use sqlite:///path.");
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (path.Length >= 3 && path[0] == '/' && char.IsAsciiLetter(path[1]) && path[2] == ':') path = path[1..];
        if (path.Length == 0 || path.EndsWith('/'))
            throw new InvalidOperationException($"{Option} names no database file.");
        var builder = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate };
        foreach (var (key, value) in UrlSettings.Pairs(uri.Query, Option))
            Apply(builder, key, value);
        return builder;
    }

    private static void Apply(SqliteConnectionStringBuilder builder, string key, string value)
    {
        switch (key)
        {
            case "mode": builder.Mode = Pick(Modes, key, value); break;
            case "cache": builder.Cache = Pick(Caches, key, value); break;
            default:
                throw new InvalidOperationException(
                    $"{Option} carries the query option '{key}', which is not mapped; the options are mode, cache.");
        }
    }

    private static T Pick<T>(Dictionary<string, T> choices, string key, string value) =>
        choices.TryGetValue(value, out var picked)
            ? picked
            : throw new InvalidOperationException(
                $"{Option} query option '{key}' is not one of {string.Join(", ", choices.Keys)}.");
}
