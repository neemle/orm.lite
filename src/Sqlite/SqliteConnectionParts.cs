using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sql;
using SQLitePCL;

namespace Neemle.OrmLite.Sqlite;

internal sealed class OrmSqliteParameter : SqliteParameter
{
    public override object? Value
    {
        get => base.Value;
        set => base.Value = SqliteValueCodec.Encode(value);
    }
}

internal sealed class OrmSqliteCommand : SqliteCommand
{
    public override SqliteParameter CreateParameter() => new OrmSqliteParameter();

    // A migration unit's statement timeout is the wait of the commands made inside it, never of the commands that take or
    // give up the write lock (BEGIN IMMEDIATE and COMMIT, which the driver makes itself): their wait is the connection's
    // own, the unit's lock timeout when it declared one.
    internal required int LockWait { get; init; }

    // The wait a command starts with (the migration unit's statement timeout, else the connection's): the library's
    // choice, not a caller's, so it never counts as an explicit timeout.
    internal required int InitialTimeout { init => base.CommandTimeout = value; }

    private bool _explicitTimeout;

    // A timeout the caller assigned is theirs, 0 (no limit) included, whichever of it and the text came first.
    public override int CommandTimeout
    {
        get => base.CommandTimeout;
        set
        {
            _explicitTimeout = true;
            base.CommandTimeout = value;
        }
    }

    [AllowNull]
    public override string CommandText
    {
        get => base.CommandText;
        set
        {
            base.CommandText = value;
            if (!_explicitTimeout && TransactionControl.Is(value)) base.CommandTimeout = LockWait;
        }
    }

    public override int ExecuteNonQuery()
    {
        BeginStatement();
        return base.ExecuteNonQuery();
    }

    public override object? ExecuteScalar()
    {
        BeginStatement();
        return base.ExecuteScalar();
    }

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        BeginStatement();
        return base.ExecuteDbDataReader(behavior);
    }

    private void BeginStatement()
    {
        if (Connection is OrmSqliteConnection connection) connection.BeginStatement();
    }
}

internal static class TransactionControl
{
    private static readonly string[] s_words = ["BEGIN", "COMMIT", "END", "ROLLBACK"];

    // Whether the first word of the text is one that starts or ends a transaction.
    internal static bool Is(string? text)
    {
        var span = text.AsSpan().TrimStart();
        var length = 0;
        while (length < span.Length && char.IsAsciiLetter(span[length])) length++;
        foreach (var word in s_words)
            if (span[..length].Equals(word, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

internal sealed class OrmSqliteConnection(string connectionString, Version minimum) : SqliteConnection(connectionString)
{
    private static long s_transactions;

    private SqliteTransaction? _transaction;

    private bool _writeTransaction;

    private long _transactionId;

    private string _transactionAt = "";

    private long _statementId;

    private string _statementAt = "";

    internal string? Actor { get; set; }

    internal long CurrentId => InTransaction ? _transactionId : _statementId;

    internal string CurrentAt => InTransaction ? _transactionAt : _statementAt;

    private bool InTransaction => _transaction is { Connection: not null };

    internal void BeginStatement()
    {
        if (InTransaction) return;
        _statementId = Interlocked.Increment(ref s_transactions);
        _statementAt = SqliteValueCodec.Timestamp(DateTime.UtcNow);
    }

    public override void Open()
    {
        base.Open();
        try
        {
            Prepare();
        }
        catch
        {
            Close();
            throw;
        }
    }

    public override void Close()
    {
        if (State == ConnectionState.Open) ForgetHistoryFunctions();
        base.Close();
        ForgetIdentity();
    }

    private void ForgetIdentity()
    {
        Actor = null;
        _transaction = null;
        _writeTransaction = false;
        _transactionId = 0;
        _transactionAt = "";
        _statementId = 0;
        _statementAt = "";
    }

    public override SqliteCommand CreateCommand() =>
        new OrmSqliteCommand
        {
            Connection = this,
            LockWait = DefaultTimeout,
            InitialTimeout = MigrationStatementTimeout.For(this) ?? DefaultTimeout,
            Transaction = InTransaction ? _transaction : null,
        };

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        var transaction = (SqliteTransaction)base.BeginDbTransaction(isolationLevel);
        Track(transaction);
        return transaction;
    }

    internal SqliteTransaction BeginMetadataTransaction()
    {
        var transaction = BeginTransaction(deferred: true);
        Track(transaction);
        return transaction;
    }

    internal SqliteTransaction BeginWriteTransaction(IsolationLevel level = IsolationLevel.Unspecified)
    {
        var transaction = BeginTransaction(level, deferred: false);
        Track(transaction);
        _writeTransaction = true;
        return transaction;
    }

    internal bool OwnsWriteTransaction(DbTransaction transaction) => _writeTransaction
        && ReferenceEquals(_transaction, transaction) && ReferenceEquals(transaction.Connection, this);

    private void Track(SqliteTransaction transaction)
    {
        _writeTransaction = false;
        _transactionId = Interlocked.Increment(ref s_transactions);
        _transactionAt = SqliteValueCodec.Timestamp(DateTime.UtcNow);
        _transaction = transaction;
    }

    // Prepare runs on EVERY Open, also on a pooled handle that already carries the library's functions, and that is
    // deliberate (ORML-531: measured on Microsoft.Data.Sqlite 10.0.13 with its SQLitePCLRaw bundle, no defect found):
    //  - The static functions (orm_ilike, orm_json_*, orm_epoch_millis, orm_decimal_fits and the two decimal
    //    aggregates) PERSIST on the pooled handle across Close and Open. Registering a name again replaces the
    //    function and SQLitePCL releases the old delegate, so repeating it is idempotent: after 100000 pooled Opens
    //    there was one handle, the same function rows, no native growth and no managed growth.
    //  - The orm_decimal collation does NOT persist: the driver removes a collation it registered when its wrapper
    //    closes. It must therefore be registered on every Open; a registration that skips a handle it has seen would
    //    leave COLLATE orm_decimal failing on the second lease.
    //  - The address of a freed handle is handed out again (10000 unpooled Opens returned one address), so no cache can
    //    be keyed by the handle, and Microsoft.Data.Sqlite has no public hook for a pool entry to key one by instead.
    //  - The history functions capture this wrapper, so Close removes them (ForgetHistoryFunctions) and Open registers
    //    them again; a stale one would call into a closed wrapper.
    // The price is about 59 microseconds per Open on one measured machine (an ORM Open plus Close about 64, a plain
    // pooled one about 5), per lease and not per statement. Revisit when the driver keeps the collation after Close,
    // when it offers a per-pool-entry hook, or when the cost of an Open shows in a profile. Pinned by
    // SqlitePooledRegistrationLifetimeTests (tests/Integration); its collation canary fails the day the driver changes.
    private void Prepare()
    {
        SqliteVersionGuard.Require(ServerVersion, minimum);
        var handle = Handle
            ?? throw new InvalidOperationException("the connection has no engine handle to register functions on.");
        SqliteFunctions.Register(handle);
        SqliteJsonFunctions.Register(handle);
        SqliteDecimal.Register(this, handle);
        RegisterHistoryFunctions();
        using var pragma = CreateCommand();
        pragma.CommandText = new SqlWriter()
            .Atom("PRAGMA").Atom("case_sensitive_like").Atom("=").Atom("ON").ToString();
        pragma.ExecuteNonQuery();
    }

    private void RegisterHistoryFunctions()
    {
        const int flags = SqliteFunctions.TextUtf8 | SqliteFunctions.Innocuous;
        Register(SqliteFunctions.Actor, flags, context =>
        {
            if (Actor is { } actor) raw.sqlite3_result_text(context, actor);
            else raw.sqlite3_result_null(context);
        });
        Register(SqliteFunctions.Transaction, flags, context => raw.sqlite3_result_int64(context, CurrentId));
        Register(SqliteFunctions.TransactionTime, flags, context => raw.sqlite3_result_text(context, CurrentAt));
    }

    private void ForgetHistoryFunctions()
    {
        if (Handle is not { } handle) return;
        foreach (var name in new[] { SqliteFunctions.Actor, SqliteFunctions.Transaction, SqliteFunctions.TransactionTime })
            raw.sqlite3_create_function(handle, name, 0, SqliteFunctions.TextUtf8, null, (delegate_function_scalar?)null);
    }

    private void Register(string name, int flags, Action<sqlite3_context> body)
    {
        var handle = Handle ?? throw new InvalidOperationException("the connection has no engine handle to register " + name + " on.");
        var result = raw.sqlite3_create_function(handle, name, 0, flags, null, (context, _, _) => body(context));
        if (result != raw.SQLITE_OK)
            throw new SqliteException("the connection function " + name + " could not be registered.", result);
    }
}

internal static class SqliteVersionGuard
{
    internal static void Require(string serverVersion, Version minimum)
    {
        if (!Version.TryParse(serverVersion, out var found) || found < minimum)
            throw new NotSupportedException(
                $"SQLite {serverVersion} is older than the minimum {minimum} that provider 'sqlite' supports; "
                + "use Microsoft.Data.Sqlite 10.0.13 or newer, which bundles SQLite 3.53.3.");
    }
}

internal sealed class SqliteDataSource(string connectionString, Version minimum) : DbDataSource
{
    private readonly string _opened = SqliteDatabaseKey.Pin(connectionString);

    public override string ConnectionString => _opened;

    protected override DbConnection CreateDbConnection() => new OrmSqliteConnection(_opened, minimum);

    protected override async ValueTask DisposeAsyncCore()
    {
        using var probe = new SqliteConnection(_opened);
        SqliteConnection.ClearPool(probe);
        await base.DisposeAsyncCore();
    }
}
