using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

internal static class MaintenanceDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not (["sqlite" or "postgres"] or ["sqlite" or "postgres", "vacuum" or "writes"]))
        {
            Console.Error.WriteLine("Usage: maintenance sqlite|postgres [vacuum|writes]");
            return 1;
        }

        var scratch = await GraphDemoDatabase.OpenAsync(args[0]);
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            var schema = OrmSchema.Of("demo_maintenance", NoteOrm.Descriptor);
            await db.MigrateAsync(schema.Contributions());
            ok = args.Length == 2
                ? await WriteMaintenanceCaseAsync(db, includeAnalyzeAndReindex: args[1] == "writes")
                : await CheckpointCaseAsync(db);
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "maintenance chapter ok; scratch removed" : "maintenance chapter FAILED");
        if (args is [_, "writes"]) Console.WriteLine($"24. maintenance: {(ok ? "ok" : "FAILED")}");
        return ok ? 0 : 1;
    }

    private static async Task<bool> CheckpointCaseAsync(OrmContext db)
    {
        var note = new Note { Id = Guid.NewGuid(), Title = "checkpoint note", Body = "committed", Stars = 3 };
        await NoteOrm.InsertAsync(db, note);

        var before = await NoteOrm.GetAsync(db, note.Id);
        var checkpoint = await CheckpointAsync(db);
        var after = await NoteOrm.GetAsync(db, note.Id);
        var preserved = Matches(before, note) && Matches(after, note);
        Console.WriteLine(preserved ? "committed note preserved" : "committed note read FAILED");
        return checkpoint && preserved;
    }

    private static async Task<bool> WriteMaintenanceCaseAsync(OrmContext db, bool includeAnalyzeAndReindex)
    {
        var retained = new Note { Id = Guid.NewGuid(), Title = "retained note", Body = "keep", Stars = 3 };
        var deleted = new Note { Id = Guid.NewGuid(), Title = "disposable note", Body = "remove", Stars = 1 };
        await NoteOrm.InsertAsync(db, retained);
        await NoteOrm.InsertAsync(db, deleted);
        await NoteOrm.DeleteAsync(db, deleted.Id);

        var result = await db.Maintenance.VacuumAsync();
        Console.WriteLine($"vacuum: {result.Status}");
        if (includeAnalyzeAndReindex)
        {
            await db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = NoteOrm.Descriptor });
            Console.WriteLine("analyze: Completed");
            await db.Maintenance.ReindexAsync(new ReindexRequest { Table = NoteOrm.Descriptor });
            Console.WriteLine("reindex: Completed");
        }
        var preserved = Matches(await NoteOrm.GetAsync(db, retained.Id), retained);
        var absent = await NoteOrm.GetAsync(db, deleted.Id) is null;
        Console.WriteLine(preserved && absent
            ? "retained note preserved; deleted note absent" : "vacuum row check FAILED");
        return result.Status == MaintenanceStatus.Completed && preserved && absent;
    }

    private static async Task<bool> CheckpointAsync(OrmContext db)
    {
        try
        {
            var result = await db.Maintenance.CheckpointAsync();
            Console.WriteLine($"checkpoint: {result.Status}");
            return db.Provider.Id == "sqlite" && result.Status == MaintenanceStatus.Completed;
        }
        catch (CapabilityNotSupportedException error) when (db.Provider.Id == "postgres"
            && error.Provider == "postgres" && error.Capability == Capability.Checkpoint
            && error.Node == nameof(OrmMaintenance.CheckpointAsync))
        {
            Console.WriteLine("checkpoint: Capability.Checkpoint unavailable");
            return true;
        }
    }

    private static bool Matches(Note? read, Note expected) =>
        read is not null && read.Id == expected.Id && read.Title == expected.Title
        && read.Body == expected.Body && read.Stars == expected.Stars;
}
