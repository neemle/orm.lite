using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using SQLitePCL;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.PoolOptions;

[Collection(SqlitePoolCollection.Name)]
public sealed class SqlitePooledRegistrationLifetimeTests(ITestOutputHelper output) : IDisposable
{
    private const int Opens = 5000;

    private const int Warmup = 200;

    private const int Checkpoint = 500;

    private const long HeapBound = 256 * 1024;

    private const int Sentinel = -1234;

    private const string OrmFunctions =
        "SELECT count(*) FROM pragma_function_list WHERE name LIKE 'orm\\_%' ESCAPE '\\'";

    private const string HistoryFunctions =
        "SELECT count(*) FROM pragma_function_list WHERE name IN ('orm_actor', 'orm_tx', 'orm_tx_at')";

    private const string CollationRows = "SELECT count(*) FROM pragma_collation_list WHERE name = 'orm_decimal'";

    private const string DecimalOrder = "SELECT '9' < '10' COLLATE orm_decimal";

    private const string TextOrder = "SELECT '9' < '10'";

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-lifetime-it-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, true);
    }

    private string ConnectionString() => new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".db"),
        Mode = SqliteOpenMode.ReadWriteCreate,
        Pooling = true,
    }.ConnectionString;

    private static OrmSqliteConnection Orm(string connectionString)
    {
        var connection = new OrmSqliteConnection(connectionString, SqliteProvider.MinimumVersion);
        connection.Open();
        return connection;
    }

    private static SqliteConnection Plain(string connectionString)
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    private static IntPtr HandleOf(SqliteConnection connection) => connection.Handle!.DangerousGetHandle();

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static void Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Mark(SqliteConnection connection) => Run(connection, "PRAGMA cache_size = " + Sentinel);

    private static void AssertPooled(SqliteConnection connection, IntPtr handle)
    {
        Assert.Equal(handle, HandleOf(connection));
        Assert.Equal(Sentinel, Scalar(connection, "PRAGMA cache_size"));
    }

    private static void Churn(Func<SqliteConnection> open, IntPtr handle, int count, Action<SqliteConnection>? check)
    {
        for (var i = 1; i <= count; i++)
        {
            var connection = open();
            try
            {
                if (i == 1 || i % Checkpoint == 0)
                {
                    AssertPooled(connection, handle);
                    check?.Invoke(connection);
                }
                else Assert.Equal(handle, HandleOf(connection));
            }
            finally
            {
                connection.Close();
                connection.Dispose();
            }
        }
    }

    private static long Settled()
    {
        for (var round = 0; round < 3; round++)
        {
            GC.Collect(2, GCCollectionMode.Forced, true);
            GC.WaitForPendingFinalizers();
        }
        return GC.GetTotalMemory(true);
    }

    private static long HeapGrowth(Action loop)
    {
        var before = Settled();
        loop();
        return Settled() - before;
    }

    [Fact(DisplayName = "a pooled Open and Close loop registers nothing more and holds nothing more (ORML-531)")]
    public void Pooled_open_close_loop_registers_nothing_more_and_holds_nothing_more()
    {
        var connectionString = ConnectionString();
        long first;
        IntPtr handle;
        using (var lease = Orm(connectionString))
        {
            handle = HandleOf(lease);
            Mark(lease);
            first = Scalar(lease, OrmFunctions);
            Assert.True(first > 3, "the first Open registered the library functions");
            lease.Close();
        }
        Func<SqliteConnection> orm = () => Orm(connectionString);
        Func<SqliteConnection> plain = () => Plain(connectionString);
        Action<SqliteConnection> registered = connection =>
        {
            Assert.Equal(first, Scalar(connection, OrmFunctions));
            Assert.Equal(1, Scalar(connection, "SELECT orm_decimal_fits('1.5', 5, 2)"));
            Assert.Equal(1, Scalar(connection, CollationRows));
        };
        Churn(orm, handle, Warmup, registered);
        Churn(plain, handle, Warmup, null);

        var nativeBefore = raw.sqlite3_memory_used();
        var ormHeap = HeapGrowth(() => Churn(orm, handle, Opens, registered));
        var nativeAfter = raw.sqlite3_memory_used();
        var controlHeap = HeapGrowth(() => Churn(plain, handle, Opens, null));

        output.WriteLine($"opens={Opens} functions={first} nativeDelta={nativeAfter - nativeBefore} "
            + $"ormHeap={ormHeap} controlHeap={controlHeap} net={ormHeap - controlHeap} bound={HeapBound}");
        Assert.Equal(0, nativeAfter - nativeBefore);
        Assert.True(ormHeap - controlHeap < HeapBound,
            $"the ORM loop grew the managed heap by {ormHeap - controlHeap} bytes more than a plain pooled loop "
            + $"(ORM {ormHeap}, control {controlHeap}): something is held per Open");
    }

    [Fact(DisplayName = "the decimal collation orders numerically on every lease of a pooled handle (ORML-531)")]
    public void Decimal_collation_works_on_every_lease()
    {
        var connectionString = ConnectionString();
        IntPtr handle = default;
        for (var lease = 1; lease <= 3; lease++)
        {
            using var connection = Orm(connectionString);
            if (lease == 1) handle = HandleOf(connection);
            Assert.Equal(handle, HandleOf(connection));
            Assert.Equal(0, Scalar(connection, TextOrder));
            Assert.Equal(1, Scalar(connection, DecimalOrder));
            connection.Close();
        }
    }

    [Fact(DisplayName = "driver contract canary: the driver removes the collation when the wrapper closes (ORML-531)")]
    public void Driver_contract_canary_the_driver_removes_the_collation_on_close()
    {
        var connectionString = ConnectionString();
        IntPtr handle;
        using (var lease = Orm(connectionString))
        {
            handle = HandleOf(lease);
            Assert.Equal(1, Scalar(lease, DecimalOrder));
            lease.Close();
        }

        using var plain = Plain(connectionString);

        Assert.Equal(handle, HandleOf(plain));
        var refused = Assert.Throws<SqliteException>(() => Scalar(plain, DecimalOrder));
        Assert.Contains("no such collation sequence", refused.Message);
    }

    [Fact(DisplayName = "the history functions are removed on Close and the static functions stay (ORML-531)")]
    public void History_functions_are_removed_on_close_and_static_functions_stay()
    {
        var connectionString = ConnectionString();
        IntPtr handle;
        long open;
        using (var lease = Orm(connectionString))
        {
            handle = HandleOf(lease);
            open = Scalar(lease, OrmFunctions);
            Assert.Equal(3, Scalar(lease, HistoryFunctions));
            lease.Close();
        }

        using var plain = Plain(connectionString);

        Assert.Equal(handle, HandleOf(plain));
        Assert.Equal(0, Scalar(plain, HistoryFunctions));
        Assert.Equal(open - 3, Scalar(plain, OrmFunctions));
        Assert.Equal(1, Scalar(plain, "SELECT orm_decimal_fits('1.5', 5, 2)"));
    }
}
