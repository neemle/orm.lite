using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Npgsql;

namespace OrmLiteDemo;

internal static class RowLockWaitDemo
{
    internal static async Task<int> RunChapterAsync(string[] args)
    {
        var provider = args.FirstOrDefault() ?? "sqlite";
        var scratch = await GraphDemoDatabase.OpenAsync(provider);
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            Console.WriteLine($"query-sql provider={db.Provider.Id} runtime={Environment.Version}");
            await db.MigrateAsync();
            var hierarchy = await HierarchyChapter.RunAsync(db);
            var rowLocks = await RunAsync(db);
            ok = hierarchy && rowLocks;
        }
        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "query-sql chapter ok; scratch removed" : "query-sql chapter FAILED");
        return ok ? 0 : 1;
    }

    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var locked = Guid.NewGuid();
        var available = Guid.NewGuid();
        await LedgerAccountOrm.InsertAsync(db, new LedgerAccount { Id = locked, Owner = $"locked {locked}" });
        await LedgerAccountOrm.InsertAsync(db, new LedgerAccount { Id = available, Owner = $"available {available}" });

        var ok = db.Provider.Id == "sqlite"
            ? await SqliteAsync(db, locked)
            : await PostgresAsync(db, locked, available);
        Console.WriteLine($"17g. row-lock wait policies: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task<bool> PostgresAsync(OrmContext db, Guid locked, Guid available)
    {
        await using var holding = await UnitOfWork.BeginAsync(db);
        var held = await LedgerAccountOrm.Query(db).On(holding).Where(account => account.Id == locked)
            .ForUpdate().FirstOrDefaultAsync();
        if (held is null || !await NoWaitRejectedAsync(db, locked)) return false;

        // NOWAIT aborted the contender's transaction. Run SKIP LOCKED in a new transaction while the first holds.
        await using var skipping = await UnitOfWork.BeginAsync(db);
        var eligible = LedgerAccountOrm.Query(db).On(skipping)
            .Where(account => account.Id == locked || account.Id == available);
        var rows = await WithWait(eligible, LockWait.SkipLocked).ToListAsync();
        return rows.Count == 1 && rows[0].Id == available;
    }

    private static async Task<bool> NoWaitRejectedAsync(OrmContext db, Guid locked)
    {
        await using var contender = await UnitOfWork.BeginAsync(db);
        try
        {
            var query = LedgerAccountOrm.Query(db).On(contender).Where(account => account.Id == locked);
            await WithWait(query, LockWait.NoWait).ToListAsync();
            return false;
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return true;
        }
    }

    private static async Task<bool> SqliteAsync(OrmContext db, Guid id)
    {
        var defaultWait = await LedgerAccountOrm.Query(db).Where(account => account.Id == id)
            .ForUpdate().FirstOrDefaultAsync();
        return defaultWait?.Id == id && Refuses(db, LockWait.NoWait) && Refuses(db, LockWait.SkipLocked);
    }

    private static bool Refuses(OrmContext db, LockWait policy)
    {
        try
        {
            _ = WithWait(LedgerAccountOrm.Query(db), policy);
            return false;
        }
        catch (CapabilityNotSupportedException error) when (error.Capability == Capability.RowLockWait)
        {
            return true;
        }
    }

    // This demo runs a provider-specific operation and deliberately checks the other provider's refusal.
    // The analyzer checks both configured providers at every call site. The public method still validates at runtime.
#pragma warning disable ORMLITE016
    private static Query<LedgerAccount> WithWait(Query<LedgerAccount> query, LockWait policy) => query.ForUpdate(policy);
#pragma warning restore ORMLITE016
}
