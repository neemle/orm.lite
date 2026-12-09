using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using SQLitePCL;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.PoolOptions;

[Collection(SqlitePoolCollection.Name)]
public sealed class SqlitePooledRegistrationLifetimeTests(ITestOutputHelper output) : IDisposable
{
    private const int Rounds = 7;

    private const int Opens = 5000;

    private const int Warmup = Opens;

    private const long HeldPerOpenBound = 4;

    private const long HeapBound = HeldPerOpenBound * Opens;

    private const int Sentinel = -1234;

    private const string OrmFunctions =
        "SELECT count(*) FROM pragma_function_list WHERE name LIKE 'orm\\_%' ESCAPE '\\'";

    private const string HistoryFunctions =
        "SELECT count(*) FROM pragma_function_list WHERE name IN ('orm_actor', 'orm_tx', 'orm_tx_at')";

    private const string CollationRows = "SELECT count(*) FROM pragma_collation_list WHERE name = 'orm_decimal'";

    private const string DecimalOrder = "SELECT '9' < '10' COLLATE orm_decimal";

    private const string TextOrder = "SELECT '9' < '10'";

    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-lifetime-it-").FullName;

    private readonly List<string> _created = [];

    public void Dispose()
    {
        foreach (var connectionString in _created)
            using (var owner = new SqliteConnection(connectionString))
                SqliteConnection.ClearPool(owner);
        Directory.Delete(_folder, true);
    }

    private string ConnectionString()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".db"),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
        }.ConnectionString;
        _created.Add(connectionString);
        return connectionString;
    }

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

    private static List<(string Name, int Arity)> OrmSignatures(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT name, narg FROM pragma_function_list "
            + "WHERE name LIKE 'orm\\_%' ESCAPE '\\' ORDER BY name, narg";
        using var reader = command.ExecuteReader();
        var found = new List<(string Name, int Arity)>();
        while (reader.Read()) found.Add((reader.GetString(0), reader.GetInt32(1)));
        return found;
    }

    private static void Churn(Func<SqliteConnection> open, IntPtr handle, int count)
    {
        for (var i = 0; i < count; i++)
        {
            using var connection = open();
            Assert.Equal(handle, HandleOf(connection));
            connection.Close();
        }
    }

    private static void Probe(Func<SqliteConnection> open, IntPtr handle, Action<SqliteConnection>? check)
    {
        using var connection = open();
        AssertPooled(connection, handle);
        check?.Invoke(connection);
        connection.Close();
    }

    private static (long Heap, long Native) Settled()
    {
        for (var pass = 0; pass < 3; pass++)
        {
            GC.Collect(2, GCCollectionMode.Forced, true);
            GC.WaitForPendingFinalizers();
        }
        return (GC.GetTotalMemory(true), raw.sqlite3_memory_used());
    }

    private static (long Heap, long Native) Growth(Action loop)
    {
        var before = Settled();
        loop();
        var after = Settled();
        return (after.Heap - before.Heap, after.Native - before.Native);
    }

    private static long Median(long[] values) => values.Order().ElementAt(values.Length / 2);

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
            Assert.Equal(1, Scalar(connection, DecimalOrder));
        };
        Churn(orm, handle, Warmup);
        Churn(plain, handle, Warmup);
        Probe(orm, handle, registered);
        Probe(plain, handle, null);

        var held = new (long Heap, long Native)[Rounds];
        var control = new (long Heap, long Native)[Rounds];
        for (var round = 0; round < Rounds; round++)
        {
            held[round] = Growth(() => Churn(orm, handle, Opens));
            control[round] = Growth(() => Churn(plain, handle, Opens));
            Probe(orm, handle, registered);
            Probe(plain, handle, null);
        }

        var heap = held.Zip(control, (ours, theirs) => ours.Heap - theirs.Heap).ToArray();
        var native = held.Zip(control, (ours, theirs) => ours.Native - theirs.Native).ToArray();
        var figures = $"opens={Opens} functions={first} bound={HeapBound} "
            + $"ormHeap=[{string.Join(' ', held.Select(round => round.Heap))}] "
            + $"controlHeap=[{string.Join(' ', control.Select(round => round.Heap))}] "
            + $"ormNative=[{string.Join(' ', held.Select(round => round.Native))}] "
            + $"controlNative=[{string.Join(' ', control.Select(round => round.Native))}] "
            + $"medianHeap={Median(heap)} medianNative={Median(native)}";
        output.WriteLine(figures);
        Assert.True(Median(native) <= 0, "the engine holds more memory after each round of Opens: " + figures);
        Assert.True(Median(heap) < HeapBound, "the managed heap holds something more per Open: " + figures);
    }

    [Fact(DisplayName = "a library function removed from the pooled handle is back after the next Open (ORML-531)")]
    public void Library_functions_removed_from_the_pooled_handle_are_registered_again_by_the_next_open()
    {
        var connectionString = ConnectionString();
        IntPtr handle;
        List<(string Name, int Arity)> registered;
        using (var lease = Orm(connectionString))
        {
            handle = HandleOf(lease);
            registered = OrmSignatures(lease);
            lease.Close();
        }
        using (var plain = Plain(connectionString))
        {
            Assert.Equal(handle, HandleOf(plain));
            var left = OrmSignatures(plain);
            Assert.NotEmpty(left);
            foreach (var (name, arity) in left)
                Assert.Equal(raw.SQLITE_OK, raw.sqlite3_create_function(
                    plain.Handle, name, arity, raw.SQLITE_UTF8, null, (delegate_function_scalar?)null));
            Assert.Empty(OrmSignatures(plain));
            plain.Close();
        }

        using var next = Orm(connectionString);

        Assert.Equal(handle, HandleOf(next));
        Assert.Equal(registered, OrmSignatures(next));
        Assert.Equal(1, Scalar(next, "SELECT orm_decimal_fits('1.5', 5, 2)"));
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
