using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

internal static class RelationLoadingDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(args.FirstOrDefault() ?? "sqlite");
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            await db.MigrateAsync();
            await CreateTablesAsync(db);
            ok = await ModelLoadingAsync(db);
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "relation-loading chapter ok; scratch removed" : "relation-loading chapter FAILED");
        return ok ? 0 : 1;
    }

    private static Task CreateTablesAsync(OrmContext db)
    {
        var create = new MigrationBuilder(db.Provider)
            .CreateTable("demo_writers", t => t.Column("id", ColumnType.Uuid, false, true)
                .Column("name", ColumnType.Text, false))
            .CreateTable("demo_novels", t => t.Column("id", ColumnType.Uuid, false, true)
                .Column("writer_id", ColumnType.Uuid, false));
        return db.MigrateAsync(
            [MigrationContribution.Of("9300_demo_writers", Reversibility.Reversible, create.Nodes)]);
    }

    private static async Task<bool> ModelLoadingAsync(OrmContext db)
    {
        var writer = new DemoWriter { Id = Guid.NewGuid(), Name = "Ada" };
        await DemoWriterOrm.InsertAsync(db, writer);
        await DemoNovelOrm.InsertAsync(db, new DemoNovel { Id = Guid.NewGuid(), WriterId = writer.Id });
        await DemoNovelOrm.InsertAsync(db, new DemoNovel { Id = Guid.NewGuid(), WriterId = writer.Id });
        var eager = await DemoWriterOrm.Query(db).ToListAsync();
        var suppressed = await DemoWriterOrm.Query(db).ToListAsync(new RelationReadOptions(EagerBehavior.Suppress));
        var lazy = await LazyAsync(db, writer.Id);
        var ok = eager.Single().Novels.Count == 2 && suppressed.Single().Novels.Count == 0 && lazy;
        Console.WriteLine($"34a. relation loading: eager by model, suppressed per call, lazy on demand: {Word(ok)}");
        return ok;
    }

    private static async Task<bool> LazyAsync(OrmContext db, Guid writerId)
    {
        var limits = new GraphLimits(new GraphTraversalLimits(8, 32, 64), new GraphWorkLimits(100, 1000, 64));
        var options = new LoadingScopeOptions(limits, 4, TimeSpan.FromMinutes(2));
        await using var scope = await LoadingScope.OpenAsync(db, options);
        var novels = await DemoNovelOrm.Query(db)
            .ToListAsync(new RelationReadOptions(EagerBehavior.Suppress, scope));
        var novel = novels[0];
        var unloaded = novel.Writer is null
            && scope.State(novel, DemoNovelOrm.Paths.Writer).State == RelationLoadState.Unloaded;
        await scope.LoadAsync(novel, DemoNovelOrm.Paths.Writer);
        return unloaded && novel.Writer?.Id == writerId;
    }

    private static string Word(bool ok) => ok ? "ok" : "FAILED";
}
