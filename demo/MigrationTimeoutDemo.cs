using System.Data.Common;
using System.Diagnostics;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17j: a migration says how long its unit may wait for a lock and how long a statement may run, with two typed
// calls on its builder and no SQL. The first migration declares both and fits; the second declares a one-second lock
// timeout and meets a row another transaction holds, so its unit fails within about a second, is rolled back and leaves
// no row in schema_migrations. On PostgreSQL the server's lock_timeout ends the wait; on SQLite the unit's lock wait does.
internal static class MigrationTimeoutDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var fitsVersion = "9000_limits_fit_" + token;
        var waitsVersion = "9001_limits_wait_" + token;
        var table = "limit_notes_" + token;

        // A migration with limits it stays within: both are applied to its unit only, and the unit is recorded.
        var fitting = new MigrationBuilder(db.Provider)
            .LockTimeout(TimeSpan.FromSeconds(5))
            .StatementTimeout(TimeSpan.FromSeconds(30))
            .CreateTable(table, t => t.Column("id", ColumnType.Uuid));
        var fits = MigrationContribution.Of(fitsVersion, Reversibility.Reversible, fitting.Nodes, options: fitting.Options);
        await db.MigrateAsync([fits]);
        var applied = await RecordedAsync(db, fitsVersion) == 1;

        // Another transaction holds an account row. A migration that must change that row and declares a one-second
        // lock timeout gives up after about a second instead of waiting on the holder. The holder begins when the run asks
        // the migration for its plan, which is after the run has read the history and before the unit begins: the
        // limit belongs to the unit, so the read of the history is not what waits.
        var held = Guid.NewGuid();
        await LedgerAccountOrm.InsertAsync(db, new LedgerAccount { Id = held, Owner = $"held {held}" });
        var waiting = new MigrationBuilder(db.Provider)
            .LockTimeout(TimeSpan.FromSeconds(1))
            .DeleteData("ledger_accounts", "id", held);
        UnitOfWork? holding = null;
        var clock = new Stopwatch();
        var waits = MigrationContribution.Of(waitsVersion, Reversibility.Irreversible, waiting.Nodes, options: waiting.Options) with
        {
            Plan = _ =>
            {
                holding = UnitOfWork.BeginAsync(db).GetAwaiter().GetResult();
                LedgerAccountOrm.Query(db).On(holding).Where(account => account.Id == held).ForUpdate()
                    .FirstOrDefaultAsync().GetAwaiter().GetResult();
                clock.Start();
                return (waiting.Nodes, waiting.Options);
            },
        };
        var failed = false;
        try
        {
            await db.MigrateAsync([waits]);
        }
        catch (DbException)
        {
            failed = true;
        }
        clock.Stop();
        if (holding is not null) await holding.DisposeAsync();

        var cutShort = clock.Elapsed >= TimeSpan.FromMilliseconds(700) && clock.Elapsed < TimeSpan.FromSeconds(10);
        var rolledBack = await RecordedAsync(db, waitsVersion) == 0
            && await LedgerAccountOrm.GetAsync(db, held) is not null;

        // Put the schema back: the derived Down drops the table under the limits the Up declared.
        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, fits);
        var reverted = await RecordedAsync(db, fitsVersion) == 0;

        var ok = applied && failed && cutShort && rolledBack && reverted;
        Console.WriteLine(
            $"17j. migration limits: applied within them {applied}, lock wait over the limit failed the unit {failed} "
            + $"in about a second {cutShort}, rolled back with no history row {rolledBack}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task<long> RecordedAsync(OrmContext db, string version)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM schema_migrations WHERE version = '" + version + "'";
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
