using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

internal static class SchemaDiffDemo
{
    private const string Token = "demo_diff";

    internal static async Task<int> RunAsync(string[] args)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(args.FirstOrDefault() ?? "sqlite");
        bool ok;
        await using (scratch)
            ok = await DiffAsync(scratch.Context);
        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "schema-diff chapter ok; scratch removed" : "schema-diff chapter FAILED");
        return ok ? 0 : 1;
    }

    private static async Task<bool> DiffAsync(OrmContext db)
    {
        await db.MigrateAsync(OrmSchema.Of(Token, Items()).Contributions());
        var after = OrmSchema.Of(Token,
            Items().Property("Note", "note", ColumnType.Text, true, false),
            EntityDescriptor.Of("DiffTag", "demo_diff_tags", true)
                .Property("Id", "id", ColumnType.Text, false, true));
        var scope = new SchemaDiffScope("demo-diff", db.Provider.Id == "postgres" ? "public" : "main",
            ["demo_diff_items", "demo_diff_tags"]);
        var target = new SchemaDiffTarget(after, "v2", scope, new SchemaDiffLimits(8, 40, 120, 20, 500));
        var report = SchemaDiff.Compare(target, await SchemaDiff.ObserveAsync(db, target));
        var found = report.Changes.Select(c => $"{c.Kind} {c.Object.Table}.{c.Object.Column}").ToArray();
        var ok = report.Status == SchemaDiffStatus.Changes && found.SequenceEqual(
            ["AddNullableColumn demo_diff_items.note", "CreateTable demo_diff_tags."]);
        Console.WriteLine(
            $"37. schema diff: items(id,title) against items(id,title,note) and tags(id): {found.Length} changes, "
            + $"a nullable column and a new table: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static EntityDescriptor Items() => EntityDescriptor.Of("DiffItem", "demo_diff_items", true)
        .Property("Id", "id", ColumnType.Text, false, true)
        .Property("Title", "title", ColumnType.Text, true, false);
}
