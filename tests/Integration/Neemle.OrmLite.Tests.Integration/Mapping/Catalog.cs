using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Mapping;

// Reads a PostgreSQL table's columns from information_schema, as "name:is_nullable" sorted by name.
internal static class Catalog
{
    internal static async Task<IReadOnlyList<string>> ColumnsAsync(MappingEngine engine, string table)
    {
        await using var conn = (NpgsqlConnection)await engine.Db.DataSource.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT column_name, is_nullable FROM information_schema.columns WHERE table_name = @t ORDER BY column_name", conn);
        cmd.Parameters.AddWithValue("t", table);
        var columns = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) columns.Add(reader.GetString(0) + ":" + reader.GetString(1));
        return columns;
    }

    // A PostgreSQL table's index definitions (pg_indexes.indexdef), the primary key's left out, sorted.
    internal static async Task<IReadOnlyList<string>> IndexesAsync(MappingEngine engine, string table)
    {
        await using var conn = (NpgsqlConnection)await engine.Db.DataSource.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT indexdef FROM pg_indexes WHERE tablename = @t AND indexname NOT LIKE '%pkey' ORDER BY indexdef", conn);
        cmd.Parameters.AddWithValue("t", table);
        var indexes = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) indexes.Add(reader.GetString(0));
        return indexes;
    }
}
