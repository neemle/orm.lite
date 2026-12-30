// What this file shows
//   The `materialized-views` case: the same code on PostgreSQL and SQLite. On PostgreSQL it creates a materialized
//   view in a migration, reads it with the generated query, changes the base table, reads the same (stale) rows,
//   refreshes and reads the new rows. SQLite has no materialized views (capability MaterializedView=None): creating one
//   and refreshing one are refused with CapabilityNotSupportedException before any statement runs, and the case checks
//   that nothing was created.
//
// Library features exercised here
//   [View(name, Materialized = true)] (TopScore.cs),
//   MigrationBuilder.From<T>().Where(...).AsView<TView>(...)
//   and CreateView (the migration emits CREATE MATERIALIZED VIEW), db.RefreshMaterializedViewAsync<TView>() (REFRESH
//   MATERIALIZED VIEW), and the generated TopScoreOrm.Query for reads.

using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

internal static class MaterializedViewDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var provider = args.FirstOrDefault() ?? "sqlite";
        GraphDemoDatabase? scratch = null;
        var ok = false;
        try
        {
            scratch = await GraphDemoDatabase.OpenAsync(provider);
            Console.WriteLine(
                "materialized-views provider=" + scratch.Context.Provider.Id + " runtime=" + Environment.Version);
            ok = await CaseAsync(scratch.Context);
        }
        catch (Exception error) { Console.Error.WriteLine("materialized-views failed: " + error); }
        finally { if (scratch is not null) await scratch.DisposeAsync(); }
        ok &= scratch?.CleanupSucceeded == true;
        Console.WriteLine(ok ? "materialized-views ok; scratch removed" : "materialized-views FAILED");
        Console.WriteLine($"26. materialized views: {(ok ? "ok" : "FAILED")}");
        return ok ? 0 : 1;
    }

    private static async Task<bool> CaseAsync(OrmContext db)
    {
        // The base table and two scores; only ada has five points or more.
        await db.MigrateAsync(OrmSchema.Of("demo_matviews", ScoreOrm.Descriptor).Contributions());
        await ScoreOrm.InsertAsync(db, new Score { Id = Guid.NewGuid(), Player = "ada", Points = 7 });
        await ScoreOrm.InsertAsync(db, new Score { Id = Guid.NewGuid(), Player = "bo", Points = 3 });

        // The definition, written with the typed query layer: no SQL text.
        var builder = new MigrationBuilder(db.Provider);
        var top = builder.From<Score>().Where(s => s.Points >= 5)
            .AsView<TopScore>(c => c
                .Column(v => v.Id, s => s.Id)
                .Column(v => v.Player, s => s.Player)
                .Column(v => v.Points, s => s.Points));
        try
        {
            await MigrationRunner.ApplyAsync(db.DataSource, db.Provider, builder.CreateView(top).Nodes);
        }
        catch (CapabilityNotSupportedException refused)
        {
            return await RefusedAsync(db, refused);
        }

        var created = await PlayersAsync(db);
        Console.WriteLine("  created: " + created);
        await ScoreOrm.InsertAsync(db, new Score { Id = Guid.NewGuid(), Player = "cy", Points = 9 });
        var stale = await PlayersAsync(db);
        Console.WriteLine("  after a new score, before refresh: " + stale);
        await db.RefreshMaterializedViewAsync<TopScore>();
        var refreshed = await PlayersAsync(db);
        Console.WriteLine("  after refresh: " + refreshed);
        return created == "ada" && stale == "ada" && refreshed == "ada,cy";
    }

    private static async Task<bool> RefusedAsync(OrmContext db, CapabilityNotSupportedException refused)
    {
        Console.WriteLine("  create refused: " + refused.Capability + " on '" + refused.Provider + "'");
        var refresh = false;
        try { await db.RefreshMaterializedViewAsync<TopScore>(); }
        catch (CapabilityNotSupportedException) { refresh = true; }
        Console.WriteLine("  refresh refused: " + refresh);
        // Nothing was created: reading the view fails because there is no such object.
        var absent = false;
        try { await TopScoreOrm.Query(db).ToListAsync(); }
        catch (Exception) { absent = true; }
        Console.WriteLine("  no view was created: " + absent);
        return refused.Capability == Capability.MaterializedView && refresh && absent;
    }

    private static async Task<string> PlayersAsync(OrmContext db) =>
        string.Join(",", (await TopScoreOrm.Query(db).ToListAsync())
            .Select(r => r.Player).Order(StringComparer.Ordinal));
}
