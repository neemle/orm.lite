using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using static OrmLiteDemo.DemoResult;

#pragma warning disable ORMLITE016

namespace OrmLiteDemo;

internal static class IndexOptionsDemo
{
    private const string Table = "ledger_accounts";

    internal static async Task<int> RunAsync(string[] args)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(args.FirstOrDefault() ?? "sqlite");
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            await db.MigrateAsync();
            ok = await NullsAsync(db);
            ok &= await CollationAsync(db);
            ok &= await TypedKeyAsync(db);
            ok &= await OnlineAsync(db);
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "index-options chapter ok; scratch removed" : "index-options chapter FAILED");
        return ok ? 0 : 1;
    }

    private static async Task<bool> NullsAsync(OrmContext db)
    {
        var sqlite = db.Provider.Id == "sqlite";
        var create = new MigrationBuilder(db.Provider)
            .CreateIndex("ix_demo_nulls", Table, IndexTerm.Asc("balance").NullsFirst());
        var ok = sqlite
            ? await RefusedAsync(db, Version("9101_demo_nulls", create), Capability.IndexNullsOrdering)
            : await CreatedAsync(db, Version("9101_demo_nulls", create), "ix_demo_nulls", "NULLS FIRST");
        var what = sqlite ? "refused by name" : "stored in the catalog";
        Console.WriteLine($"30a. index NULLS FIRST: {what}: {Word(ok)}");
        return ok;
    }

    private static async Task<bool> CollationAsync(OrmContext db)
    {
        var collation = db.Provider.Id == "sqlite" ? "NOCASE" : "C";
        var create = new MigrationBuilder(db.Provider)
            .CreateIndex("ix_demo_collation", Table, IndexTerm.Asc("owner").Collate(collation));
        var version = Version("9102_demo_collation", create);
        var ok = await CreatedAsync(db, version, "ix_demo_collation", "\"" + collation + "\"");
        Console.WriteLine($"30b. index collation: {collation} read back from the catalog: {Word(ok)}");
        return ok;
    }

    private static async Task<bool> TypedKeyAsync(OrmContext db)
    {
        var sqlite = db.Provider.Id == "sqlite";
        var create = new MigrationBuilder(db.Provider)
            .CreateTable("demo_index_docs", t => t.Column("id", ColumnType.Uuid, false, true)
                .Column("doc", ColumnType.Json))
            .CreateIndex("ix_demo_typed", "demo_index_docs",
                IndexTerm.JsonKeyOf("doc", "size", JsonValueOrder.Number));
        var version = Version("9103_demo_typed", create);
        var ok = sqlite
            ? await CreatedAsync(db, version, "ix_demo_typed", "orm_json_number")
            : await RefusedAsync(db, version, Capability.TypedJsonKeyIndex);
        var what = sqlite ? "built over the number read" : "refused by name";
        Console.WriteLine($"30c. typed JSON key index: {what}: {Word(ok)}");
        return ok;
    }

    private static async Task<bool> OnlineAsync(OrmContext db)
    {
        var sqlite = db.Provider.Id == "sqlite";
        var create = new MigrationBuilder(db.Provider).CreateIndexConcurrently("ix_demo_online", Table, "owner");
        var version = Version("9104_demo_online", create);
        var ok = sqlite
            ? await RefusedAsync(db, version, Capability.OnlineIndex)
            : await BuiltBesideAWriterAsync(db, version);
        var what = sqlite ? "refused by name" : "an insert passes while the build waits for an older writer";
        Console.WriteLine($"30d. online index: {what}: {Word(ok)}");
        return ok;
    }

    private static async Task<bool> BuiltBesideAWriterAsync(OrmContext db, MigrationContribution online)
    {
        await using var other = await DemoContexts.OpenBesideAsync(db);
        Task build;
        bool waited;
        await using (var writing = await UnitOfWork.BeginAsync(db))
        {
            await LedgerAccountOrm.Query(db).On(writing).InsertManyAsync([Account("older writer")]);
            build = await DemoContention.StartAsync(reached =>
            {
                reached();
                return other.MigrateAsync([online]);
            });
            waited = await DemoContention.SeesLockWaitAsync(db) && await DemoContention.StaysAsync(build);
            var during = Task.Run(() => LedgerAccountOrm.Query(db).InsertManyAsync([Account("during")]));
            await during.WaitAsync(TimeSpan.FromSeconds(5));
            await writing.CommitAsync();
        }

        await build.WaitAsync(TimeSpan.FromSeconds(30));
        return waited && (await DefinitionAsync(db, "ix_demo_online")).Contains("owner", StringComparison.Ordinal);
    }

    private static Row<LedgerAccount> Account(string owner) => new Row<LedgerAccount>()
        .With(a => a.Id, Guid.NewGuid()).With(a => a.Owner, owner).With(a => a.Balance, 1m);

    private static MigrationContribution Version(string version, MigrationBuilder create) =>
        MigrationContribution.Of(version, Reversibility.Reversible, create.Nodes);

    private static async Task<bool> CreatedAsync(
        OrmContext db, MigrationContribution version, string index, string expected)
    {
        await db.MigrateAsync([version]);
        return (await DefinitionAsync(db, index)).Contains(expected, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<bool> RefusedAsync(
        OrmContext db, MigrationContribution version, Capability capability)
    {
        try
        {
            await db.MigrateAsync([version]);
            return false;
        }
        catch (CapabilityNotSupportedException refused) when (refused.Capability == capability)
        {
            return true;
        }
    }

    private static async Task<string> DefinitionAsync(OrmContext db, string index)
    {
        var table = index == "ix_demo_typed" ? "demo_index_docs" : Table;
        await using var connection = await db.DataSource.OpenConnectionAsync();
        var indexes = await db.Provider.CreateCatalog(connection).IndexesAsync(table);
        return indexes.FirstOrDefault(i => i.Name == index)?.Definition ?? "";
    }
}
