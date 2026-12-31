using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

internal static class WriteFeaturesDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(args.FirstOrDefault() ?? "sqlite");
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            await db.MigrateAsync();
            ok = await UpsertAsync(db);
            ok &= await TrashAsync(db);
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "write-features chapter ok; scratch removed" : "write-features chapter FAILED");
        return ok ? 0 : 1;
    }

    private static async Task<bool> UpsertAsync(OrmContext db)
    {
        await NoteOrm.Query(db).UpsertAsync(Draft("first"), [n => n.Title], OnConflict.DoUpdate,
            [UpsertSet<Note>.Inserted(n => n.Body)]);
        await NoteOrm.Query(db).UpsertAsync(Draft("second"), [n => n.Title], OnConflict.DoUpdate,
            [UpsertSet<Note>.Inserted(n => n.Body), UpsertSet<Note>.Increment(n => n.Stars, 1)]);
        await NoteOrm.Query(db).UpsertAsync(Draft("third"), [n => n.Title], OnConflict.DoNothing);
        var rows = await NoteOrm.Query(db).Where(n => n.Title == "upserted").ToListAsync();
        var ok = rows.Count == 1 && rows[0].Body == "second" && rows[0].Stars == 2;
        Console.WriteLine($"33a. upsert: insert, update with an increment, then do nothing: one row, {Word(ok)}");
        return ok;
    }

    private static Row<Note> Draft(string body) => new Row<Note>()
        .With(n => n.Id, Guid.NewGuid()).With(n => n.Title, "upserted").With(n => n.Body, body)
        .With(n => n.Stars, 1);

    private static async Task<bool> TrashAsync(OrmContext db)
    {
        var tenant = Guid.NewGuid();
        var gone = new Draft { Id = Guid.NewGuid(), TenantId = tenant, Title = "gone" };
        var kept = new Draft { Id = Guid.NewGuid(), TenantId = tenant, Title = "kept" };
        await DraftOrm.InsertAsync(db, gone);
        await DraftOrm.InsertAsync(db, kept);
        await DraftOrm.DeleteAsync(db, gone.Id);
        var listed = await ListAsync(db, tenant);
        var elsewhere = await ListAsync(db, Guid.NewGuid());
        var ok = listed.Rows.Count == 1 && listed.Rows[0].Id == gone.Id && !listed.HasMore
            && elsewhere.Rows.Count == 0;
        Console.WriteLine($"33b. trash list: the deleted draft alone, none for another tenant: {Word(ok)}");
        return ok;
    }

    private static Task<SoftTrashPage> ListAsync(OrmContext db, Guid tenant)
    {
        if (!OrmMeta.TryGetSoftEntry(typeof(Draft), out var entry))
            throw new InvalidOperationException("Draft is not registered as a soft-delete entity");
        return SoftTrashRead.ListAsync(db, [entry], tenant, new SoftTrashFilter(), 0, 10);
    }

    private static string Word(bool ok) => ok ? "ok" : "FAILED";
}
