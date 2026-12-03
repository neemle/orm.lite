using System.Data.Common;
using Neemle.OrmLite;

namespace OrmLiteDemo;

// Chapter 17u: the admission queue in front of the connection pool. Before the library opens a connection it waits in a
// first-in first-out queue until the pool has one to spare; the queue never rejects a caller, and the caller's own
// cancellation is the only way out of it. SQLite allows one connection per database by default, so the chapter holds that
// one lease, queues four flows behind it, cancels one of them and lets go: the other three run one at a time in the order
// they arrived. While the slot is held a call on the Ops lane (and on SQLite a checkpoint) still runs, because
// maintenance is never queued. On PostgreSQL the default is the pool's size (100), so the chapter opens a second context
// with OrmLite:Admission:Request:MaxActive=1 and shows the same thing there.
internal static class AdmissionQueueDemo
{
    internal static async Task<bool> RunAsync(OrmContext db, OrmLiteOptions used)
    {
        // A second context over the same database, built by this chapter from the same settings: SQLite's scratch file is
        // the one the first context uses, and there are no diagnostics (their sink belongs to the first context). On
        // PostgreSQL it states a limit of one; on SQLite it states none at all, so it shows the default.
        var options = OrmLiteOptions.Load();
        options.Path ??= used.Path;
        options.Diagnostics.StatementLevel = OrmLogLevel.None;
        options.Diagnostics.SlowThresholdMilliseconds = 0;
        var sqlite = db.Provider.Id == "sqlite";
        if (!sqlite) options.Admission.Request.MaxActive = 1;
        await using var limited = await OrmLite.OpenAsync(options);
        return await ShowAsync(limited, checkpoint: sqlite);
    }

    private static async Task<bool> ShowAsync(OrmContext db, bool checkpoint)
    {
        var order = new List<string>();
        using var cancel = new CancellationTokenSource();
        var names = new[] { "A", "B", "C", "D" };
        var flows = new List<Task>();
        DbConnection holder;
        using (DbLane.Enter(DbLaneKind.Request)) holder = await db.DataSource.OpenConnectionAsync();

        foreach (var name in names)
        {
            // The open is called here, so it has reached the queue when it returns: the arrival order is the loop order.
            ValueTask<DbConnection> open;
            using (DbLane.Enter(DbLaneKind.Request))
                open = db.DataSource.OpenConnectionAsync(name == "C" ? cancel.Token : CancellationToken.None);
            flows.Add(RunFlowAsync(name, open, order));
        }
        var queued = flows.All(flow => !flow.IsCompleted);

        // Maintenance is never queued: an Ops-lane read and, on SQLite, a checkpoint run while the one slot is held.
        bool maintenance;
        using (DbLane.Enter(DbLaneKind.Ops))
        {
            await using var ops = await db.DataSource.OpenConnectionAsync();
            maintenance = ops.State == System.Data.ConnectionState.Open;
        }
        if (checkpoint) maintenance &= (await db.Maintenance.CheckpointAsync()).Status is MaintenanceStatus.Completed or MaintenanceStatus.Busy;

        // C gives up its place: only its own token removes it from the queue, and nobody else is affected.
        await cancel.CancelAsync();
        var cancelled = false;
        try { await flows[2]; }
        catch (OperationCanceledException) { cancelled = true; }

        await holder.DisposeAsync();
        await Task.WhenAll(flows.Where((_, i) => i != 2));

        var ran = string.Join(",", order);
        var ok = queued && maintenance && cancelled && ran == "A,B,D" && order.Count == 3;
        Console.WriteLine(
            $"17u. admission queue: four flows queued behind one held lease {queued}, maintenance ran meanwhile {maintenance}, "
            + $"C cancelled left the queue {cancelled}, the others ran one at a time in arrival order [{ran}]: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task RunFlowAsync(string name, ValueTask<DbConnection> open, List<string> order)
    {
        await using var connection = await open;
        lock (order) order.Add(name);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1";
        await command.ExecuteScalarAsync();
    }
}
