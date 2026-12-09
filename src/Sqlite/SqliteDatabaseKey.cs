using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Sqlite;

internal static class SqliteDatabaseKey
{
    private static readonly ConditionalWeakTable<DbDataSource, string> Fixed = new();

    /// <summary>
    /// The key of a data source, fixed at its first use: the canonical name of the first name seen for the database
    /// file, so that every name of one file (a hard link, and a bind mount where the host reads a file id) keys one
    /// gate; a shared in-memory name; null for a private database. See <see cref="SqliteFileIds"/>.
    /// </summary>
    internal static string? Of(DbDataSource source) => Of(source, SqliteFileIds.Default);

    // The registry is a parameter for the tests, which settle over a fake file-id probe; nothing mutable is static.
    internal static string? Of(DbDataSource source, SqliteFileIds ids)
    {
        if (!Fixed.TryGetValue(source, out var key))
            key = Fixed.GetValue(source, each => Settled(each.ConnectionString, ids));
        return key.Length == 0 ? null : key;
    }

    internal static string? Of(string connectionString) => Of(connectionString, DataDirectory());

    internal static string? Of(string connectionString, string? dataDirectory) =>
        Named(connectionString, dataDirectory).Key;

    // The path key of today, and whether it names a file (a file may have other names; a memory database or none has
    // no file and is never looked up).
    private static (string? Key, bool IsFile) Named(string connectionString, string? dataDirectory)
    {
        var (file, memory) = SqliteDataSourceName.Opened(connectionString, dataDirectory);
        if (memory is not null) return ("memory:" + memory, false);
        return file is null ? (null, false) : (SqliteFileIdentity.Canonical(file), true);
    }

    private static string Settled(string connectionString, SqliteFileIds ids)
    {
        var (key, isFile) = Named(connectionString, DataDirectory());
        return key is null ? string.Empty : isFile ? ids.Settle(key) : key;
    }

    internal static string Pin(string connectionString) => Pin(connectionString, DataDirectory());

    internal static string Pin(string connectionString, string? dataDirectory)
    {
        try
        {
            var builder = new SqliteConnectionStringBuilder(connectionString);
            if (SqliteDataSourceName.Pinned(builder, dataDirectory) is not { } file) return connectionString;
            builder.DataSource = file;
            return builder.ConnectionString;
        }
        catch (Exception refusal) when (refusal is ArgumentException or IOException or NotSupportedException)
        {
            return connectionString;
        }
    }

    private static string? DataDirectory() => AppDomain.CurrentDomain.GetData("DataDirectory") as string;
}
