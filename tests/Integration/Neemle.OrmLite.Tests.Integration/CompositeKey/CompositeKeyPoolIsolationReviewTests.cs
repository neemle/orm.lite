// Provenance: ORML-333, FULL pass, round 2 (SPD-01).
using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.CompositeKey;

[Collection(SqlitePoolCollection.Name)]
public sealed class CompositeKeyPoolIsolationReviewTests
{
    [Fact]
    public async Task Teardown_preserves_an_unrelated_warm_pool()
    {
        var path = Path.Combine(
            Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db");

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = true
        }.ToString();

        using var neighbour = new SqliteConnection(connectionString);

        try
        {
            var fixture = new CompositeKeyExecutedSqliteTests();
            await fixture.InitializeAsync();

            try
            {
                neighbour.Open();
                var original = neighbour.Handle;
                Assert.NotNull(original);
                neighbour.Close();

                neighbour.Open();
                Assert.Same(original, neighbour.Handle);
                neighbour.Close();
            }
            finally
            {
                await fixture.DisposeAsync();
            }

            neighbour.Open();
            using var command = neighbour.CreateCommand();
            command.CommandText = "CREATE TEMP TABLE pool_probe (id INTEGER)";
            command.ExecuteNonQuery();
            neighbour.Close();

            var second = new CompositeKeyExecutedSqliteTests();
            await second.InitializeAsync();
            await second.DisposeAsync();

            neighbour.Open();
            command.CommandText =
                "SELECT COUNT(*) FROM sqlite_temp_master " +
                "WHERE name = 'pool_probe'";

            Assert.Equal(1L, Convert.ToInt64(command.ExecuteScalar()));
        }
        finally
        {
            neighbour.Close();
            SqliteConnection.ClearPool(neighbour);
            File.Delete(path);
        }
    }
}
