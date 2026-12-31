using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using static OrmLiteDemo.DemoResult;

#pragma warning disable ORMLITE016

namespace OrmLiteDemo;

internal static class MaintenanceChecksDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(args.FirstOrDefault() ?? "sqlite");
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            await db.MigrateAsync();
            ok = await IntegrityAsync(db);
            ok &= await ExclusiveAsync(db);
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "maintenance-checks chapter ok; scratch removed" : "maintenance-checks chapter FAILED");
        return ok ? 0 : 1;
    }

    private static async Task<bool> IntegrityAsync(OrmContext db)
    {
        var sqlite = db.Provider.Id == "sqlite";
        bool ok;
        try
        {
            var result = await db.Maintenance.CheckIntegrityAsync();
            ok = sqlite && result.Status == MaintenanceStatus.Completed && result.Findings.Count == 0;
        }
        catch (CapabilityNotSupportedException refused) when (refused.Capability == Capability.IntegrityCheck)
        {
            ok = !sqlite;
        }

        var what = sqlite ? "the whole database, no findings" : "refused by name";
        Console.WriteLine($"31a. integrity check: {what}: {Word(ok)}");
        return ok;
    }

    private static async Task<bool> ExclusiveAsync(OrmContext db)
    {
        var note = new Note { Id = Guid.NewGuid(), Title = "behind the gate", Body = "kept" };
        await NoteOrm.InsertAsync(db, note);
        await using var other = await DemoContexts.OpenBesideAsync(db);
        var request = new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(10) };
        Note? found = null;
        Task read;
        bool waited;
        await using (var scope = await db.Maintenance.AcquireExclusiveAsync(request))
        {
            read = await DemoContention.StartAsync(async reached =>
            {
                reached();
                found = await NoteOrm.GetAsync(other, note.Id);
            });
            waited = await DemoContention.StaysAsync(read);
            await scope.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = NoteOrm.Descriptor });
        }

        await read.WaitAsync(DemoContention.Bound);
        var ok = waited && found?.Body == "kept";
        Console.WriteLine($"31b. exclusive maintenance: a read from another context waits for the scope: {Word(ok)}");
        return ok;
    }
}
