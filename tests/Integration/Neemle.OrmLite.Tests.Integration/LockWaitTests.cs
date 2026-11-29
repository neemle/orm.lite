using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-130 on a real PostgreSQL with two connections: one transaction holds a row lock; the other asks with NOWAIT
// (the server's lock_not_available, 55P03, at once) or SKIP LOCKED (the rows nobody holds).
public sealed class PostgresLockWaitTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private OrmContext Db => database.Context;

    private async Task<(NpgsqlConnection Connection, NpgsqlTransaction Transaction)> HoldAsync(long id)
    {
        var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("SELECT id FROM branches WHERE id = @id FOR UPDATE", connection, transaction);
        command.Parameters.AddWithValue("id", id);
        await command.ExecuteScalarAsync();
        return (connection, transaction);
    }

    private async Task<T> ContendAsync<T>(Func<Query<Branch>, Task<T>> read)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        return await read(QueryModel.Branches(Db).On(connection, transaction));
    }

    [SkippableFact]
    public async Task NoWait_on_a_locked_row_surfaces_the_server_lock_error_at_once()
    {
        database.RequireAvailable();
        var (holder, held) = await HoldAsync(2);
        await using var _ = holder;
        try
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                ContendAsync(q => q.Where(b => b.Id == 2).ForUpdate(LockWait.NoWait).ToListAsync()));
            var keyed = await Assert.ThrowsAsync<PostgresException>(() =>
                ContendAsync(q => q.Where(b => b.Id == 2).ForNoKeyUpdate(LockWait.NoWait).ToListAsync()));

            Assert.Equal("55P03", error.SqlState);
            Assert.Equal("55P03", keyed.SqlState);
        }
        finally
        {
            await held.RollbackAsync();
        }
    }

    [SkippableFact]
    public async Task SkipLocked_returns_the_rows_nobody_holds()
    {
        database.RequireAvailable();
        var (holder, held) = await HoldAsync(2);
        await using var _ = holder;
        try
        {
            var rows = await ContendAsync(q =>
                q.Where(b => b.ParentId == 1 || b.Id == 1).OrderBy(b => b.Id).ForUpdate(LockWait.SkipLocked).ToListAsync());
            var keyed = await ContendAsync(q =>
                q.Where(b => b.Id == 2 || b.Id == 3).OrderBy(b => b.Id).ForNoKeyUpdate(LockWait.SkipLocked).ToListAsync());
            var none = await ContendAsync(q => q.Where(b => b.Id == 2).ForUpdate(LockWait.SkipLocked).ToListAsync());

            Assert.Equal(new long[] { 1L, 3 }, rows.Select(b => b.Id));
            Assert.Equal(new long[] { 3L }, keyed.Select(b => b.Id));
            Assert.Empty(none);
        }
        finally
        {
            await held.RollbackAsync();
        }
    }

    [SkippableFact]
    public async Task Without_contention_every_policy_reads_and_locks_the_row()
    {
        database.RequireAvailable();

        var noWait = await ContendAsync(q => q.Where(b => b.Id == 5).ForUpdate(LockWait.NoWait).ToListAsync());
        var skip = await ContendAsync(q => q.Where(b => b.Id == 5).ForUpdate(LockWait.SkipLocked).ToListAsync());
        var wait = await ContendAsync(q => q.Where(b => b.Id == 5).ForUpdate(LockWait.Wait).ToListAsync());
        var plain = await ContendAsync(q => q.Where(b => b.Id == 5).ForUpdate().ToListAsync());
        var keyed = await ContendAsync(q => q.Where(b => b.Id == 5).ForNoKeyUpdate().ToListAsync());

        Assert.All([noWait, skip, wait, plain, keyed], rows => Assert.Equal(new long[] { 5L }, rows.Select(b => b.Id)));
    }

    [SkippableFact]
    public void An_undefined_wait_is_refused()
    {
        database.RequireAvailable();

        Assert.Throws<ArgumentOutOfRangeException>(() => QueryModel.Branches(Db).ForUpdate((LockWait)42));
    }
}

// SQLite has no row locks of its own (the existing ForUpdate is emulated by its single writer), so it refuses a wait
// policy by name before anything runs; the default wait still reads.
public sealed class SqliteLockWaitTests(SqliteDatabase database) : IClassFixture<SqliteDatabase>
{
    private OrmContext Db => database.Context;

    [Fact]
    public async Task A_wait_policy_is_refused_and_the_default_wait_reads()
    {
        var noWait = Assert.Throws<CapabilityNotSupportedException>(() => QueryModel.Branches(Db).ForUpdate(LockWait.NoWait));
        var skip = Assert.Throws<CapabilityNotSupportedException>(() => QueryModel.Branches(Db).ForUpdate(LockWait.SkipLocked));
        var keyed = Assert.Throws<CapabilityNotSupportedException>(() =>
            QueryModel.Branches(Db).ForNoKeyUpdate(LockWait.SkipLocked));

        Assert.Equal(Capability.RowLockWait, noWait.Capability);
        Assert.Contains("cannot fail at once on a locked row", noWait.Message);
        Assert.Contains("cannot skip a locked row", skip.Message);
        Assert.Equal("ForNoKeyUpdate", keyed.Node);
        Assert.Equal(new long[] { 3L }, (await QueryModel.Branches(Db).Where(b => b.Id == 3).ForUpdate(LockWait.Wait).ToListAsync())
            .Select(b => b.Id));
    }
}
