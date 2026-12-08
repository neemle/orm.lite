using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.WriteModel;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.UnitCommit;

/// <summary>
/// ORML-419 on a real PostgreSQL: after a statement of a unit failed or was cancelled the server has aborted the
/// transaction and answers COMMIT with ROLLBACK, so CommitAsync used to return normally and report a commit that kept
/// nothing. It now throws TransactionAbortedException, commits nothing and leaves the unit disposable; a unit that never
/// failed, or that undid the failure to a savepoint, still commits.
/// </summary>
public sealed class PostgresUnitCommitAbortTests(PostgresEngine engine) : EngineTests<PostgresEngine>(engine)
{
    private const string Ddl = "CREATE TABLE IF NOT EXISTS uc_items (id bigint PRIMARY KEY)";

    private static long s_next = DateTime.UtcNow.Ticks;

    private static long NewId() => Interlocked.Increment(ref s_next);

    private async Task<OrmContext> ArrangedAsync()
    {
        var db = Db;
        await using (var raw = Engine.Raw())
        {
            await raw.OpenAsync();
            await using var create = raw.CreateCommand();
            create.CommandText = Ddl;
            await create.ExecuteNonQueryAsync();
        }
        return db;
    }

    private static async Task RunAsync(UnitOfWork unit, string sql, CancellationToken ct = default)
    {
        await using var command = unit.Connection.CreateCommand();
        command.Transaction = unit.Transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(ct);
    }

    private static Task InsertAsync(UnitOfWork unit, long id) =>
        RunAsync(unit, "INSERT INTO uc_items (id) VALUES (" + id + ")");

    // A typed statement on a table that is not there: the server fails it with 42P01 and aborts the transaction.
    private static Task FailingTypedAsync(UnitOfWork unit) => unit.ExecuteAsync(
        new Delete(new TableRef("uc_missing_table"), new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new Param(0, 1L, "id"))])));

    private async Task<long> CountAsync(long id) =>
        await Engine.ScalarAsync("SELECT COUNT(*) FROM uc_items WHERE id = " + id);

    [SkippableFact(DisplayName = "ORML-419 AC1 AC2 CommitAsync after a typed statement of the unit failed throws and keeps nothing")]
    public async Task Commit_after_a_failed_statement_throws_and_keeps_nothing()
    {
        var db = await ArrangedAsync();
        var id = NewId();

        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            await InsertAsync(unit, id);
            await Assert.ThrowsAnyAsync<DbException>(() => FailingTypedAsync(unit));

            var refusal = await Assert.ThrowsAsync<TransactionAbortedException>(unit.CommitAsync);

            Assert.Equal("postgres", refusal.Provider);
            Assert.Equal("25P02", Assert.IsType<PostgresException>(refusal.InnerException).SqlState);
            Assert.False(unit.Committed);
        }

        Assert.Equal(0, await CountAsync(id));
    }

    [SkippableFact(DisplayName = "ORML-419 AC1 AC2 CommitAsync after a statement of the unit was cancelled on the server throws")]
    public async Task Commit_after_a_cancelled_statement_throws_and_keeps_nothing()
    {
        var db = await ArrangedAsync();
        var id = NewId();

        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            await InsertAsync(unit, id);
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(unit, "SELECT pg_sleep(30)", cancel.Token));

            await Assert.ThrowsAsync<TransactionAbortedException>(unit.CommitAsync);
            Assert.False(unit.Committed);
        }

        Assert.Equal(0, await CountAsync(id));
    }

    [SkippableFact(DisplayName = "ORML-419 AC1 the refusal is repeatable and the unit still disposes without an error")]
    public async Task The_refused_unit_stays_disposable()
    {
        var db = await ArrangedAsync();
        var unit = await UnitOfWork.BeginAsync(db);
        await Assert.ThrowsAnyAsync<DbException>(() => FailingTypedAsync(unit));

        await Assert.ThrowsAsync<TransactionAbortedException>(unit.CommitAsync);
        await Assert.ThrowsAsync<TransactionAbortedException>(unit.CommitAsync);

        await unit.DisposeAsync();
        Assert.False(unit.Committed);
    }

    [SkippableFact(DisplayName = "ORML-419 AC2 a unit that undid the failed statement to a savepoint still commits what it wrote")]
    public async Task A_failure_undone_to_a_savepoint_still_commits()
    {
        var db = await ArrangedAsync();
        var kept = NewId();

        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            await InsertAsync(unit, kept);
            await RunAsync(unit, "SAVEPOINT uc_before");
            await Assert.ThrowsAnyAsync<DbException>(() => FailingTypedAsync(unit));
            await RunAsync(unit, "ROLLBACK TO SAVEPOINT uc_before");

            await unit.CommitAsync();

            Assert.True(unit.Committed);
        }

        Assert.Equal(1, await CountAsync(kept));
    }

    [SkippableFact(DisplayName = "ORML-419 AC2 a unit without a failure commits and keeps its rows")]
    public async Task A_healthy_unit_commits()
    {
        var db = await ArrangedAsync();
        var id = NewId();

        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            await InsertAsync(unit, id);
            await unit.CommitAsync();
            Assert.True(unit.Committed);
        }

        Assert.Equal(1, await CountAsync(id));
    }

    [SkippableFact(DisplayName = "ORML-419 AC1 a unit whose backend was terminated surfaces the driver error at commit, not TransactionAbortedException")]
    public async Task A_terminated_backend_surfaces_the_driver_error_at_commit()
    {
        var db = await ArrangedAsync();
        var unit = await UnitOfWork.BeginAsync(db);
        await using var pidCommand = unit.Connection.CreateCommand();
        pidCommand.Transaction = unit.Transaction;
        pidCommand.CommandText = "SELECT pg_backend_pid()";
        var pid = (int)(await pidCommand.ExecuteScalarAsync())!;
        await using (var raw = Engine.Raw())
        {
            await raw.OpenAsync();
            await using var terminate = raw.CreateCommand();
            terminate.CommandText = "SELECT pg_terminate_backend(" + pid + ")";
            await terminate.ExecuteScalarAsync();
        }
        await Task.Delay(500);

        var failure = await Record.ExceptionAsync(unit.CommitAsync);

        Assert.IsNotType<TransactionAbortedException>(failure);
        Assert.IsType<PostgresException>(failure);
        Assert.False(unit.Committed);
        await unit.DisposeAsync();
    }
}
