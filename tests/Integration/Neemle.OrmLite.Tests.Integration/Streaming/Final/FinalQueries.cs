using System.Data.Common;

namespace Neemle.OrmLite.Tests.Integration.Streaming.Final;

internal static class FinalQueries
{
    internal static async Task<int> ScalarAsync(DbConnection connection, DbTransaction? transaction)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
