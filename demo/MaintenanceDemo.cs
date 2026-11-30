using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

internal static class MaintenanceDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not ["sqlite" or "postgres"])
        {
            Console.Error.WriteLine("Usage: maintenance sqlite|postgres");
            return 1;
        }

        var scratch = await GraphDemoDatabase.OpenAsync(args[0]);
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            var schema = OrmSchema.Of("demo_maintenance", NoteOrm.Descriptor);
            await db.MigrateAsync(schema.Contributions());
            var note = new Note { Id = Guid.NewGuid(), Title = "checkpoint note", Body = "committed", Stars = 3 };
            await NoteOrm.InsertAsync(db, note);

            var before = await NoteOrm.GetAsync(db, note.Id);
            var checkpoint = await CheckpointAsync(db);
            var after = await NoteOrm.GetAsync(db, note.Id);
            var preserved = Matches(before, note) && Matches(after, note);
            Console.WriteLine(preserved ? "committed note preserved" : "committed note read FAILED");
            ok = checkpoint && preserved;
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "maintenance chapter ok; scratch removed" : "maintenance chapter FAILED");
        return ok ? 0 : 1;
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
