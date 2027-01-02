using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

// A strict scripted connection for the SQLite migration unit. The script is the exact list of commands, in order. A
// command that is not the next one, a catalogue read outside the transaction of the plan, a pragma inside it, a token
// that is not the caller's and a step that was never asked for all fail the test. It knows nothing of SQL.
internal sealed class ScriptedSqlite : DbConnection
{
    private sealed record Step(string Text, bool Reads, object?[][] Rows, DbException? Failure, bool Optional);

    private readonly Queue<Step> _steps = new();

    private readonly List<string> _violations = [];

    private ScriptedTransaction? _transaction;

    public List<string> Sent { get; } = [];

    public List<object?[]> Bound { get; } = [];

    public CancellationToken Token { get; set; }

    public ScriptedSqlite Read(string text, params object?[][] rows)
    {
        _steps.Enqueue(new Step(text, true, rows, null, false));
        return this;
    }

    // A read that the unit may make or leave out: only at the end of a script.
    public ScriptedSqlite MayRead(string text, params object?[][] rows)
    {
        _steps.Enqueue(new Step(text, true, rows, null, true));
        return this;
    }

    // A statement that the unit may send or leave out, and that succeeds: only at the end of a script.
    public ScriptedSqlite MayRun(string text)
    {
        _steps.Enqueue(new Step(text, false, [], null, true));
        return this;
    }

    public ScriptedSqlite Run(string text)
    {
        _steps.Enqueue(new Step(text, false, [], null, false));
        return this;
    }

    public ScriptedSqlite Fail(string text, DbException failure)
    {
        _steps.Enqueue(new Step(text, false, [], failure, false));
        return this;
    }

    public void Done()
    {
        Assert.Empty(_violations);
        var unasked = _steps.Where(s => !s.Optional).Select(s => s.Text).ToList();
        Assert.Empty(unasked);
    }

    [AllowNull]
    public override string ConnectionString { get; set; } = "scripted";

    public override string Database => "scripted";

    public override string DataSource => "scripted";

    public override string ServerVersion => "1";

    public override ConnectionState State => ConnectionState.Open;

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    public override void Close()
    {
    }

    public override void Open()
    {
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
        _transaction = new ScriptedTransaction(this);

    protected override DbCommand CreateDbCommand() => new ScriptedCommand(this);

    private Step Next(string text, bool reads, DbTransaction? transaction, CancellationToken token, object?[] values)
    {
        Sent.Add(text);
        Bound.Add(values);
        if (!_steps.TryDequeue(out var step) || step.Text != text || step.Reads != reads)
            Violate($"unexpected {(reads ? "read" : "statement")}: {text} (next in the script: {step?.Text ?? "nothing"})");
        if (reads && !ReferenceEquals(transaction, _transaction)) Violate("a read outside the transaction: " + text);
        if (!reads && transaction is not null) Violate("a pragma inside a transaction: " + text);
        var restores = !reads && text.EndsWith("= ON", StringComparison.Ordinal);
        if (token != (restores ? CancellationToken.None : Token)) Violate("not the expected token: " + text);
        if (step!.Failure is { } failure) throw failure;
        return step;
    }

    private void Violate(string what)
    {
        _violations.Add(what);
        Assert.Fail(what);
    }

    private static DataTable Table(object?[][] rows)
    {
        var table = new DataTable();
        var width = rows.Length == 0 ? 0 : rows.Max(r => r.Length);
        for (var i = 0; i < width; i++) table.Columns.Add("c" + i, typeof(object));
        foreach (var row in rows) table.Rows.Add(row.Select(v => v ?? DBNull.Value).ToArray());
        return table;
    }

    private sealed class ScriptedTransaction(DbConnection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.Serializable;

        protected override DbConnection DbConnection => connection;

        public override void Commit() => throw new NotSupportedException();

        public override void Rollback() => throw new NotSupportedException();
    }

    private sealed class ScriptedCommand(ScriptedSqlite owner) : DbCommand
    {
        private readonly FakeParameterCollection _parameters = new();

        [AllowNull]
        public override string CommandText { get; set; } = "";

        public override int CommandTimeout { get; set; } = 30;

        public override CommandType CommandType { get; set; } = CommandType.Text;

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; } = owner;

        protected override DbParameterCollection DbParameterCollection => _parameters;

        protected override DbTransaction? DbTransaction { get; set; }

        public override void Cancel()
        {
        }

        public override void Prepare()
        {
        }

        protected override DbParameter CreateDbParameter() => new FakeParameter();

        public override int ExecuteNonQuery() => throw new NotSupportedException();

        public override object? ExecuteScalar() => throw new NotSupportedException();

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => throw new NotSupportedException();

        public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
        {
            owner.Next(CommandText, false, DbTransaction, cancellationToken, Values());
            return Task.FromResult(0);
        }

        protected override Task<DbDataReader> ExecuteDbDataReaderAsync(
            CommandBehavior behavior, CancellationToken cancellationToken)
        {
            var step = owner.Next(CommandText, true, DbTransaction, cancellationToken, Values());
            return Task.FromResult<DbDataReader>(new DataTableReader(Table(step.Rows)));
        }

        private object?[] Values() => _parameters.Items.Select(p => p.Value).ToArray();
    }
}

internal sealed class ScriptedDbException(string message) : DbException(message);
