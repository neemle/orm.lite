using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

internal static class ProviderExtensionDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(args.FirstOrDefault() ?? "sqlite");
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            await db.MigrateAsync();
            ok = await CappedAsync(db);
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(
            ok ? "provider-extension chapter ok; scratch removed" : "provider-extension chapter FAILED");
        return ok ? 0 : 1;
    }

    private static async Task<bool> CappedAsync(OrmContext db)
    {
        foreach (var word in new[] { "a", "b", "c", "d" })
            await NoteOrm.InsertAsync(db, new Note { Id = Guid.NewGuid(), Title = "capped " + word, Body = word });
        IProviderFactory inner = db.Provider.Id == "sqlite"
            ? Neemle.OrmLite.Sqlite.SqliteProviderFactory.Instance
            : Neemle.OrmLite.Postgres.PostgresProviderFactory.Instance;
        var factory = new CappedProviderFactory(inner);
        ProviderRegistry.Register(factory);
        await using var capped = await DemoContexts.OpenBesideAsync(db, factory.Id);
        var plain = await NoteOrm.Query(db).OrderBy(n => n.Title).Take(4).ToListAsync();
        var own = await NoteOrm.Query(capped).OrderBy(n => n.Title).Take(4).ToListAsync();
        var ok = plain.Count == 4 && own.Count == CappedSerializer.Cap
            && own.Select(n => n.Id).SequenceEqual(plain.Take(CappedSerializer.Cap).Select(n => n.Id));
        Console.WriteLine($"36. provider of your own: its visitor turns Take(4) into {own.Count} rows: {Word(ok)}");
        return ok;
    }

    private static string Word(bool ok) => ok ? "ok" : "FAILED";
}
