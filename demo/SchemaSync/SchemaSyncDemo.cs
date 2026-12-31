// What this file shows
//   The `schema-sync preview|apply` case: DevelopmentSchemaSync, a development-only command that brings a development
//   database up to the model in code. The same code runs on PostgreSQL and SQLite, against a scratch database deployed
//   from the older model (SchemaSyncModel.cs) with one row in it.
//     preview  lists what apply would do (a new nullable column, a new table) and changes nothing.
//     apply    applies those safe additive changes, keeps the row, then shows that a second apply is NoOp and that a
//              destructive model (a dropped column) is refused with the list of changes and applies nothing.
//   DEVELOPMENT ONLY: a deployed database changes through reviewed migrations, never through this command.

using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

internal static class SchemaSyncDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var verb = args.FirstOrDefault();
        var provider = args.Skip(1).FirstOrDefault() ?? "sqlite";
        if (verb is not ("preview" or "apply"))
        {
            Console.Error.WriteLine("usage: schema-sync preview|apply [sqlite|postgres]");
            return 2;
        }
        GraphDemoDatabase? scratch = null;
        var ok = false;
        try
        {
            scratch = await GraphDemoDatabase.OpenAsync(provider);
            Console.WriteLine("schema-sync " + verb + " provider=" + scratch.Context.Provider.Id + " runtime="
                + Environment.Version);
            await DeployAsync(scratch.Context);
            ok = verb == "preview" ? await PreviewAsync(scratch.Context) : await ApplyAsync(scratch.Context);
        }
        catch (Exception error) { Console.Error.WriteLine("schema-sync failed: " + error); }
        finally { if (scratch is not null) await scratch.DisposeAsync(); }
        ok &= scratch?.CleanupSucceeded == true;
        Console.WriteLine(ok ? "schema-sync ok; scratch removed" : "schema-sync FAILED");
        if (verb == "apply") Console.WriteLine($"27. development schema sync: {(ok ? "ok" : "FAILED")}");
        return ok ? 0 : 1;
    }

    // The database as an earlier version of the program left it: the old table and one row.
    private static async Task DeployAsync(OrmContext db)
    {
        await db.MigrateAsync(SchemaSyncModel.Deployed().Contributions());
        var seed = new MigrationBuilder(db.Provider)
            .InsertData("demo_sync_items", ["id", "title"],
                [Guid.Parse("30000000-0000-0000-0000-000000000001"), "kept"]);
        await MigrationRunner.ApplyAsync(db.DataSource, db.Provider, seed.Nodes);
    }

    private static string Describe(SchemaDiffReport report) =>
        report.Status + " [" + string.Join(", ", report.Changes.Select(c =>
            c.Kind + " " + c.Object.Table + (c.Object.Column is null ? "" : "." + c.Object.Column))) + "]";

    private static async Task<bool> PreviewAsync(OrmContext db)
    {
        var report = await DevelopmentSchemaSync.PreviewAsync(db, SchemaSyncModel.Current());
        Console.WriteLine("  preview: " + Describe(report));
        // Preview changed nothing: a second preview reports the same.
        var again = await DevelopmentSchemaSync.PreviewAsync(db, SchemaSyncModel.Current());
        return Describe(report) == "Changes [AddNullableColumn demo_sync_items.note, CreateTable demo_sync_tags]"
            && Describe(again) == Describe(report);
    }

    private static async Task<bool> ApplyAsync(OrmContext db)
    {
        var applied = await DevelopmentSchemaSync.ApplyAsync(db, SchemaSyncModel.Current());
        Console.WriteLine("  apply: " + Describe(applied));
        var row = (await SyncItemOrm.Query(db).ToListAsync()).Single();
        Console.WriteLine("  the old row: title=" + row.Title + " note=" + (row.Note ?? "null"));
        await SyncTagOrm.InsertAsync(db, new SyncTag { Id = Guid.NewGuid(), Label = "new table works" });
        var again = await DevelopmentSchemaSync.ApplyAsync(db, SchemaSyncModel.Current());
        Console.WriteLine("  apply again: " + Describe(again));
        var refused = "";
        try { await DevelopmentSchemaSync.ApplyAsync(db, SchemaSyncModel.Destructive()); }
        catch (DevelopmentSchemaSyncException error) { refused = Describe(error.Report); }
        Console.WriteLine("  destructive model refused: " + refused);
        var stillThere = (await SyncItemOrm.Query(db).ToListAsync()).Single().Title;
        return applied.Status == SchemaDiffStatus.Changes && row.Title == "kept" && row.Note is null
            && again.Status == SchemaDiffStatus.NoOp
            && refused.StartsWith("ManualRequired", StringComparison.Ordinal)
            && refused.Contains("DropColumn demo_sync_items.title", StringComparison.Ordinal) && stillThere == "kept";
    }
}
