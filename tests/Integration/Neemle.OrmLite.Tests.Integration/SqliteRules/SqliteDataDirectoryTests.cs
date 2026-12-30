using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SqliteRules;

[Collection("DataDirectory")]
public sealed class SqliteDataDirectoryTests
{
    private static async Task WithDataDirectoryAsync(Func<string, Task> body)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ormlite-datadir-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var previous = AppDomain.CurrentDomain.GetData("DataDirectory");
        AppDomain.CurrentDomain.SetData("DataDirectory", directory);
        try
        {
            await body(directory);
        }
        finally
        {
            AppDomain.CurrentDomain.SetData("DataDirectory", previous);
            Directory.Delete(directory, true);
        }
    }

    [Fact(DisplayName = "a data source made under a data directory pins the macro to the file the engine opens")]
    public Task A_data_source_pins_the_macro() =>
        WithDataDirectoryAsync(async directory =>
        {
            var name = "Data Source=|DataDirectory|z.db;Pooling=False";
            var source = SqliteProviderFactory.Instance.CreateDataSource(
                new OrmLiteOptions { Provider = "sqlite", ConnectionString = name }, DbLaneKind.Request);
            await using (source)
            {
                await using var connection = source.CreateConnection();
                await connection.OpenAsync();
            }

            var pinned = new SqliteConnectionStringBuilder(source.ConnectionString).DataSource;
            Assert.True(File.Exists(Path.Combine(directory, "z.db")));
            Assert.Equal(Path.Combine(directory, "z.db"), pinned);
        });
}
