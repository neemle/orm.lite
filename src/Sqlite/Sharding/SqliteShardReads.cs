using System.Data.Common;

namespace Neemle.OrmLite.Sqlite;

/// <summary>Runs one compiled read node on a connection the adapter itself opened (the read-only inspection), outside any
/// unit of work.</summary>
internal static class SqliteShardReads
{
    internal static async Task<IReadOnlyList<T>> RowsAsync<T>(
        DbConnection connection, Nodes.Node read, Func<DbDataReader, T> map, CancellationToken ct)
    {
        var statement = StatementCompiler.Compile(read, SqliteProvider.Instance, StatementKind.Read);
        await using var command = connection.CreateCommand();
        command.CommandText = statement.Text;
        foreach (var parameter in statement.Parameters) command.AddParam(parameter.Name, parameter.Value);
        var rows = new List<T>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) rows.Add(map(reader));
        return rows;
    }
}
