using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-233 on a real PostgreSQL: of several lock calls on one query the last one decides. One transaction locks a row
// through the query; a second connection asks for FOR KEY SHARE NOWAIT, which FOR UPDATE blocks and FOR NO KEY UPDATE
// does not, so the server itself says which lock the row holds.
public sealed class PostgresLockPrecedenceTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private OrmContext Db => database.Context;

    // Locks row 4 through the query in its own transaction, then reports whether another connection can still take
    // FOR KEY SHARE on it at once. The lock is released (rolled back) before the method returns.
    private async Task<string?> KeyShareAgainstAsync(Func<Query<Branch>, Query<Branch>> lockCalls)
    {
        await using var holder = new NpgsqlConnection(database.ConnectionString);
        await holder.OpenAsync();
        await using var held = await holder.BeginTransactionAsync();
        try
        {
            var locked = await lockCalls(QueryModel.Branches(Db).On(holder, held).Where(b => b.Id == 4)).ToListAsync();
            Assert.Equal(new long[] { 4L }, locked.Select(b => b.Id));

            await using var other = new NpgsqlConnection(database.ConnectionString);
            await other.OpenAsync();
            await using var probe = await other.BeginTransactionAsync();
            await using var command = new NpgsqlCommand(
                "SELECT id FROM branches WHERE id = 4 FOR KEY SHARE NOWAIT", other, probe);
            try
            {
                await command.ExecuteScalarAsync();
                return null;
            }
            catch (PostgresException error)
            {
                return error.SqlState;
            }
        }
        finally
        {
            await held.RollbackAsync();
        }
    }

    [SkippableFact]
    public async Task A_plain_lock_after_a_key_preserving_one_holds_the_row_for_update()
    {
        database.RequireAvailable();

        Assert.Equal("55P03", await KeyShareAgainstAsync(q => q.ForNoKeyUpdate().ForUpdate()));
        Assert.Equal("55P03", await KeyShareAgainstAsync(q => q.ForNoKeyUpdate(LockWait.SkipLocked).ForUpdate(LockWait.NoWait)));
    }

    [SkippableFact]
    public async Task A_key_preserving_lock_after_a_plain_one_lets_a_key_share_through()
    {
        database.RequireAvailable();

        Assert.Null(await KeyShareAgainstAsync(q => q.ForUpdate().ForNoKeyUpdate()));
        Assert.Null(await KeyShareAgainstAsync(q => q.ForNoKeyUpdate()));
    }
}
