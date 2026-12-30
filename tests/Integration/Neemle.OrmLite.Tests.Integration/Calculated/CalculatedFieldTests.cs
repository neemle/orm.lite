using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Calculated;

[Collection(ProcessStateCollection.Name)]
[ForgetsFixtureMigrations]
public sealed class CalculatedFieldTests
{
    internal static GeneratedModel Model => CalculatedNotes.Model;

    internal static object? Call(string method, params object?[] args) => CalculatedNotes.Call(method, args);

    [Fact(DisplayName = "[UC-001] calculated Lower populates list, keyed and every relation read without persisting")]
    public async Task Sqlite_calculates_reads_and_preserves_physical_schema()
    {
        var directory = Path.Combine(Path.GetTempPath(), "orm-calculated-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        SqliteProviderFactory.Register();
        await using var db = await LegacyAdmission.OpenAsync(new OrmLiteOptions
            { Provider = "sqlite", Path = Path.Combine(directory, "data.db") });
        try
        {
            await MigrationRunner.RunAsync(db.DataSource, db.Provider, Model.Contributions);
            Model.RunModuleInitializer();
            await CalculatedRoundTrip.VerifyAsync(db);
            await AssertSqliteSchemaAsync(db);
        }
        finally
        {
            await db.DisposeAsync();
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
    }

    private static async Task AssertSqliteSchemaAsync(OrmContext db)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync();
        await using var command = conn.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info('calculated_notes')";
        await using var reader = await command.ExecuteReaderAsync();
        var columns = new List<string>();
        while (await reader.ReadAsync()) columns.Add(reader.GetString(0));
        Assert.Equal(["id", "label"], columns);
    }
}
