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
    private SqliteTransaction? _transaction;

    private bool _writeTransaction;

    private bool InTransaction => _transaction is { Connection: not null };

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
        base.Close();
        _transaction = null;
        _writeTransaction = false;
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
        _transaction = transaction;
    }

    private void Prepare()
    {
        SqliteVersionGuard.Require(ServerVersion, minimum);
        var handle = Handle
            ?? throw new InvalidOperationException("the connection has no engine handle to register functions on.");
        SqliteFunctions.Register(handle);
        SqliteJsonFunctions.Register(handle);
        SqliteDecimal.Register(this, handle);
        using var pragma = CreateCommand();
        pragma.CommandText = new SqlWriter()
            .Atom("PRAGMA").Atom("case_sensitive_like").Atom("=").Atom("ON").ToString();
        pragma.ExecuteNonQuery();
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
