using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

internal static class PredicateOperatorsDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(args.FirstOrDefault() ?? "sqlite");
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            await db.MigrateAsync();
            ok = await ArrayAsync(db);
            ok &= await NullSafeAsync(db);
            ok &= await IntervalAsync(db);
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "predicates chapter ok; scratch removed" : "predicates chapter FAILED");
        return ok ? 0 : 1;
    }

    private static async Task<bool> ArrayAsync(OrmContext db)
    {
        var notes = new[] { "one", "two", "three" }
            .Select(word => new Note { Id = Guid.NewGuid(), Title = "array " + word, Body = word }).ToArray();
        foreach (var note in notes) await NoteOrm.InsertAsync(db, note);
        var wanted = new[] { notes[0].Id, notes[2].Id };
        var query = NoteOrm.Query(db).Where(n => Db.AnyOf(n.Id, wanted));
        var parameters = query.CompileSelect().Parameters.Count;
        var found = (await query.ToListAsync()).Select(n => n.Body).Order(StringComparer.Ordinal).ToArray();
        var expected = db.Provider.Id == "sqlite" ? wanted.Length : 1;
        var ok = found.SequenceEqual(["one", "three"]) && parameters == expected;
        Console.WriteLine($"29a. Db.AnyOf: {found.Length} of 3 notes, {parameters} bound parameter(s): {Word(ok)}");
        return ok;
    }

    private static async Task<bool> NullSafeAsync(OrmContext db)
    {
        var parent = new ForeignKeyParent { Id = Guid.NewGuid() };
        await ForeignKeyParentOrm.InsertAsync(db, parent);
        var owned = new ForeignKeyChild { Id = Guid.NewGuid(), ParentId = parent.Id };
        var orphan = new ForeignKeyChild { Id = Guid.NewGuid() };
        await ForeignKeyChildOrm.InsertAsync(db, owned);
        await ForeignKeyChildOrm.InsertAsync(db, orphan);
        var none = await MatchingAsync(db, null);
        var one = await MatchingAsync(db, parent.Id);
        var ok = none.SequenceEqual([orphan.Id]) && one.SequenceEqual([owned.Id]);
        Console.WriteLine(
            $"29b. Db.NullSafeEquals: null finds the row with no parent, a key finds its row: {Word(ok)}");
        return ok;
    }

    private static async Task<Guid[]> MatchingAsync(OrmContext db, Guid? wanted) =>
        (await ForeignKeyChildOrm.Query(db).Where(c => Db.NullSafeEquals(c.ParentId, wanted)).ToListAsync())
        .Select(c => c.Id).ToArray();

    private static async Task<bool> IntervalAsync(OrmContext db)
    {
        var now = await EntryAsync(db);
        var later = await EntryAsync(db);
        await LedgerEntryOrm.Query(db).Where(e => e.Id == now).SetNow(e => e.PostedAt).UpdateAsync();
        await LedgerEntryOrm.Query(db).Where(e => e.Id == later).SetNowPlusMinutes(e => e.PostedAt, 30).UpdateAsync();
        var first = (await LedgerEntryOrm.GetAsync(db, now))!.PostedAt;
        var second = (await LedgerEntryOrm.GetAsync(db, later))!.PostedAt;
        var minutes = (second - first).TotalMinutes;
        var ok = minutes is > 29 and < 31;
        Console.WriteLine($"29c. SetNowPlusMinutes: 30 minutes after the server clock: {Word(ok)}");
        return ok;
    }

    private static async Task<Guid> EntryAsync(OrmContext db)
    {
        var entry = new LedgerEntry { Id = Guid.NewGuid(), PostedAt = DateTime.UnixEpoch };
        await LedgerEntryOrm.InsertAsync(db, entry);
        return entry.Id;
    }

    private static string Word(bool ok) => ok ? "ok" : "FAILED";
}
