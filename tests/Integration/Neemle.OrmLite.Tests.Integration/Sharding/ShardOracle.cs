using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Sharding;

// The independent observer of the physical files (section 0.17): it reads a COPY of a file with the plain driver and
// its own SQL, never through the library's reader, so a wrong route cannot hide behind the code that made it. A copy,
// because reading the live file would add the oracle's own sidecars to it.
internal static class ShardOracle
{
    internal static List<(Guid Id, long Customer, string Note)> Rows(string path) => Query(path,
        "SELECT id, customer, note FROM shard_orders ORDER BY customer, id",
        r => (Guid.Parse(r.GetString(0)), r.GetInt64(1), r.GetString(2)));

    internal static List<string> Versions(string path) =>
        Query(path, "SELECT version FROM schema_migrations ORDER BY version", r => r.GetString(0));

    internal static List<string> Columns(string path) =>
        Query(path, "SELECT name FROM pragma_table_info('shard_orders') ORDER BY cid", r => r.GetString(0));

    internal static List<string> Indexes(string path) => Query(path,
        "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'shard_orders' AND name NOT LIKE " +
            "'sqlite_%' ORDER BY name",
        r => r.GetString(0));

    internal static List<(string Set, long Slot, long Version, long Count)> Stamp(string path) => Query(path,
        "SELECT set_id, slot, route_version, shard_count FROM orm_shard_stamp",
        r => (r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3)));

    internal static string Hash(string path) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    private static List<T> Query<T>(string path, string sql, Func<SqliteDataReader, T> map)
    {
        var copy = Path.Combine(Path.GetTempPath(), "oracle-" + Guid.NewGuid().ToString("N") + ".db");
        File.Copy(path, copy);
        foreach (var suffix in new[] { "-wal", "-shm" })
            if (File.Exists(path + suffix)) File.Copy(path + suffix, copy + suffix);
        try
        {
            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }.ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            var rows = new List<T>();
            while (reader.Read()) rows.Add(map(reader));
            return rows;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
                if (File.Exists(copy + suffix)) File.Delete(copy + suffix);
        }
    }
}
