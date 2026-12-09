using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.PoolOptions;

[Collection(SqlitePoolCollection.Name)]
public sealed class SqlitePooledActiveReaderLifetimeTests
{
    [Fact(DisplayName = "a Close with an active reader releases the ORM wrapper (ORML-531 FULL round 1)")]
    public void Closing_with_an_active_reader_releases_the_orm_wrapper()
    {
        var folder = Directory.CreateTempSubdirectory("ormlite-active-reader-");
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(folder.FullName, "lease.db"),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
        }.ConnectionString;

        using var plain = new SqliteConnection(connectionString);
        try
        {
            var (wrapper, handle) = CloseWithActiveReader(connectionString);

            plain.Open();
            Assert.Equal(handle, plain.Handle!.DangerousGetHandle());

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(wrapper.TryGetTarget(out _),
                "The pooled handle still roots the closed ORM wrapper.");
            GC.KeepAlive(plain);
        }
        finally
        {
            plain.Close();
            SqliteConnection.ClearPool(plain);
            folder.Delete(recursive: true);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<OrmSqliteConnection> Wrapper, IntPtr Handle)
        CloseWithActiveReader(string connectionString)
    {
        using var connection =
            new OrmSqliteConnection(connectionString, SqliteProvider.MinimumVersion);
        connection.Open();
        var handle = connection.Handle!.DangerousGetHandle();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT orm_tx() UNION ALL SELECT orm_tx()";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());

        connection.Close();
        return (new WeakReference<OrmSqliteConnection>(connection), handle);
    }
}
