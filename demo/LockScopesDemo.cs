using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Npgsql;

#pragma warning disable ORMLITE016

namespace OrmLiteDemo;

internal static class LockScopesDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(args.FirstOrDefault() ?? "sqlite");
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            await db.MigrateAsync();
            await using var other = await DemoContexts.OpenBesideAsync(db);
            ok = await SessionLockAsync(db, other);
            ok &= await NamedLockAsync(db, other);
            ok &= await KeyPreservingAsync(db, other);
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "lock-scopes chapter ok; scratch removed" : "lock-scopes chapter FAILED");
        return ok ? 0 : 1;
    }

    private static async Task<bool> SessionLockAsync(OrmContext db, OrmContext other)
    {
        var sqlite = db.Provider.Id == "sqlite";
        var ok = sqlite ? await SessionRefusedAsync(db) : await LeasedAsync(db, other);
        var what = sqlite
            ? "refused by name (SessionLock)"
            : "a second context is refused the lease until the first releases it";
        Console.WriteLine($"28a. session lock: {what}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task<bool> SessionRefusedAsync(OrmContext db)
    {
        try
        {
            await using var lease = await TryLeaseAsync(db, 28);
            return false;
        }
        catch (CapabilityNotSupportedException refused) when (refused.Capability == Capability.SessionLock)
        {
            return true;
        }
    }

    private static async Task<bool> LeasedAsync(OrmContext db, OrmContext other)
    {
        var key = Random.Shared.NextInt64();
        bool excluded;
        await using (var held = await TryLeaseAsync(db, key))
        {
            await using var second = await TryLeaseAsync(other, key);
            excluded = held is not null && second is null;
        }

        await using var taken = await TryLeaseAsync(other, key);
        return excluded && taken is not null;
    }

    private static Task<AdvisorySessionLease?> TryLeaseAsync(OrmContext db, long key) =>
        AdvisorySessionLocks.TryLeaseAsync(db.Provider, db.DataSource, key, default)
            .WaitAsync(TimeSpan.FromSeconds(10));

    private static async Task<bool> NamedLockAsync(OrmContext db, OrmContext other)
    {
        var take = new Select([new NamedLock(NamedLockKind.Exclusive, new Param(0, "demo-report"))]);
        await using var holding = await UnitOfWork.BeginAsync(db);
        await holding.RowsAsync(take, _ => true);
        var waited = await WaitsForAsync(holding, async () =>
        {
            await using var unit = await UnitOfWork.BeginAsync(other);
            await unit.RowsAsync(take, _ => true);
            await unit.CommitAsync();
        });
        var result = waited ? "ok" : "FAILED";
        Console.WriteLine($"28b. named lock: a second unit asking for the same name waits: {result}");
        return waited;
    }

    private static async Task<bool> WaitsForAsync(UnitOfWork holding, Func<Task> contend)
    {
        var contender = Task.Run(contend);
        var waited = await Task.WhenAny(contender, Task.Delay(TimeSpan.FromSeconds(1))) != contender;
        await holding.CommitAsync();
        await contender.WaitAsync(TimeSpan.FromSeconds(10));
        return waited;
    }

    private static async Task<bool> KeyPreservingAsync(OrmContext db, OrmContext other)
    {
        var sqlite = db.Provider.Id == "sqlite";
        var parent = new ForeignKeyParent { Id = Guid.NewGuid() };
        await ForeignKeyParentOrm.InsertAsync(db, parent);
        var child = new ForeignKeyChild { Id = Guid.NewGuid(), ParentId = parent.Id };
        bool ok;
        await using (var holding = await UnitOfWork.BeginAsync(db))
        {
            var held = await ForeignKeyParentOrm.Query(db).On(holding).Where(p => p.Id == parent.Id)
                .ForNoKeyUpdate().FirstOrDefaultAsync();
            ok = held is not null && (sqlite
                ? await WaitsForAsync(holding, () => ForeignKeyChildOrm.InsertAsync(other, child))
                : await PassesAsync(other, child));
        }

        var what = sqlite
            ? "the one writer makes a referencing insert wait"
            : "a referencing insert passes and a second locker is refused";
        Console.WriteLine($"28c. key-preserving row lock: {what}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task<bool> PassesAsync(OrmContext other, ForeignKeyChild child)
    {
        await ForeignKeyChildOrm.InsertAsync(other, child).WaitAsync(TimeSpan.FromSeconds(10));
        var parent = child.ParentId.GetValueOrDefault();
        await using var contender = await UnitOfWork.BeginAsync(other);
        try
        {
            await ForeignKeyParentOrm.Query(other).On(contender).Where(p => p.Id == parent)
                .ForNoKeyUpdate(LockWait.NoWait).ToListAsync();
            return false;
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return true;
        }
    }
}
