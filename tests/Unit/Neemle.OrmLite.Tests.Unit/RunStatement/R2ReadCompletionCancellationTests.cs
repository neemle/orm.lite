// Provenance (ORML-290, FULL, round 2): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed: ORML-384 owes the fix (a token cancelled while a read completes stops RowsAsync before the row is mapped).
using System.Collections;
using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// MINOR | INTRODUCED with the new cancellation-bearing RowsAsync surface.
// Scenario: ReadAsync cancels the caller's token but completes successfully.
// HEAD maps the returned row despite cancellation, or returns success if the
// read reports EOF. This is distinct from cancellation inside the mapper.
// Source: src/Runtime/StatementExecutor.cs:59.
// Smallest fix: capture ReadAsync's result, check the token immediately after
// awaiting it, then decide whether to break or map.
// The double models successful read completion racing cancellation,
// deterministically, without threads, sleeps, engines, or network access.
public sealed class R2ReadCompletionCancellationTests
{
    private const string Held = "HELD (section 803.8): ORML-384 owes the fix: a token cancelled while a read completes stops RowsAsync before the row is mapped (ORML-290 FULL round 2).";

    [Theory(Skip = Held)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Cancellation_at_read_completion_precedes_mapping_and_EOF(
        bool compiled, bool rowAvailable)
    {
        using var cancellation = new CancellationTokenSource();
        var reader = new CancellingReader(cancellation, rowAvailable);
        await using var source = new ReaderSource(reader);
        await using var context = new OrmContext(
            source, PostgresProvider.Instance);

        Node tree = new Select([new IntLit(1)]);
        var mapped = 0;

        int Map(DbDataReader _)
        {
            mapped++;
            return 1;
        }

        var error = await Record.ExceptionAsync(async () =>
        {
            if (compiled)
            {
                var statement = StatementCompiler.Compile(
                    tree, PostgresProvider.Instance, StatementKind.Read);
                await context.RowsAsync(statement, Map, cancellation.Token);
            }
            else
            {
                await context.RowsAsync(tree, Map, cancellation.Token);
            }
        });

        Assert.Equal(cancellation.Token, reader.ReadToken);
        Assert.Equal(0, mapped);
        var cancelled = Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Equal(cancellation.Token, cancelled.CancellationToken);
    }

    private sealed class ReaderSource(DbDataReader reader) : DbDataSource
    {
        public override string ConnectionString => "r2-reader-double";

        protected override DbConnection CreateDbConnection() =>
            throw new NotSupportedException("This double uses source commands.");

        protected override DbCommand CreateDbCommand(string? commandText = null) =>
            new ReaderCommand(reader) { CommandText = commandText ?? "" };
    }

    private sealed class ReaderCommand(DbDataReader reader) : DbCommand
    {
        private readonly FakeParameterCollection _parameters = new();

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string CommandText { get; set; } = "";

        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; }
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection =>
            _parameters;

        protected override DbParameter CreateDbParameter() => new FakeParameter();

        public override void Cancel() { }
        public override void Prepare() { }

        public override int ExecuteNonQuery() => throw new NotSupportedException();
        public override object? ExecuteScalar() => throw new NotSupportedException();

        protected override DbDataReader ExecuteDbDataReader(
            CommandBehavior behavior) => reader;

        protected override Task<DbDataReader> ExecuteDbDataReaderAsync(
            CommandBehavior behavior, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(reader);
        }
    }

    private sealed class CancellingReader(
        CancellationTokenSource cancellation,
        bool rowAvailable) : DbDataReader
    {
        private bool _closed;

        public CancellationToken ReadToken { get; private set; }

        public override Task<bool> ReadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadToken = cancellationToken;
            cancellation.Cancel();
            return Task.FromResult(rowAvailable);
        }

        public override bool Read() => throw new NotSupportedException();
        public override bool NextResult() => false;
        public override void Close() => _closed = true;
        public override bool IsClosed => _closed;
        public override bool HasRows => rowAvailable;
        public override int FieldCount => 1;
        public override int Depth => 0;
        public override int RecordsAffected => -1;
        public override object this[int ordinal] => 1;
        public override object this[string name] => 1;

        public override string GetName(int ordinal) => "value";
        public override int GetOrdinal(string name) => 0;
        public override string GetDataTypeName(int ordinal) => "integer";
        public override Type GetFieldType(int ordinal) => typeof(int);
        public override object GetValue(int ordinal) => 1;
        public override int GetValues(object[] values)
        {
            if (values.Length == 0) return 0;
            values[0] = 1;
            return 1;
        }

        public override bool IsDBNull(int ordinal) => false;
        public override int GetInt32(int ordinal) => 1;
        public override long GetInt64(int ordinal) => 1;
        public override short GetInt16(int ordinal) => 1;
        public override bool GetBoolean(int ordinal) => true;
        public override byte GetByte(int ordinal) => 1;
        public override char GetChar(int ordinal) => '1';
        public override string GetString(int ordinal) => "1";
        public override decimal GetDecimal(int ordinal) => 1;
        public override double GetDouble(int ordinal) => 1;
        public override float GetFloat(int ordinal) => 1;
        public override Guid GetGuid(int ordinal) => throw new NotSupportedException();
        public override DateTime GetDateTime(int ordinal) =>
            throw new NotSupportedException();

        public override long GetBytes(
            int ordinal, long dataOffset, byte[]? buffer,
            int bufferOffset, int length) => throw new NotSupportedException();

        public override long GetChars(
            int ordinal, long dataOffset, char[]? buffer,
            int bufferOffset, int length) => throw new NotSupportedException();

        public override IEnumerator GetEnumerator() =>
            Array.Empty<object>().GetEnumerator();
    }
}
