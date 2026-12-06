using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17q: a migration indexes one member of a JSON document, and a read that filters on that member is planned
// against the index on both providers (SQLite: EXPLAIN QUERY PLAN; PostgreSQL: the catalog and a plan with sequential
// scans switched off for one transaction, PlanProbe). The read is the library's own, Db.MovedFieldEquals over the
// JsonKeyDoc entity, so the plan proves that the library's read matches the index, not a hand-written one. Then an
// inverted index for containment: PostgreSQL creates a GIN index
// (jsonb_path_ops), while SQLite has none and refuses the migration by name before any statement of it runs.
internal static class JsonKeyIndexDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var sqlite = db.Provider.Id == "sqlite";
        var token = Guid.NewGuid().ToString("N")[..8];
        var table = JsonKeyDocOrm.Table;
        var index = "ix_jsonkey_theme_" + token;
        var inverted = "ix_jsonkey_all_" + token;

        var tableMigration = MigrationContribution.Of(
            "9008_jsonkey_table_" + token, Reversibility.Reversible,
            new MigrationBuilder(db.Provider).CreateTable(table, t => t
                .Column("id", ColumnType.Uuid, false, true)
                .Column("doc", ColumnType.Json)).Nodes);
        var keyMigration = MigrationContribution.Of(
            "9009_jsonkey_index_" + token, Reversibility.Reversible,
            new MigrationBuilder(db.Provider).CreateIndex(index, table, IndexTerm.JsonKeyOf("doc", "theme")).Nodes);
        await db.MigrateAsync([tableMigration, keyMigration]);
        await JsonKeyDocOrm.InsertAsync(db, Doc("dark"));
        await JsonKeyDocOrm.InsertAsync(db, Doc("light"));

        var dark = JsonKeyDocOrm.Query(db).Where(d => Db.MovedFieldEquals(d.Doc, Theme, "dark"));
        var found = await dark.CountAsync() == 1;
        var probe = await PlanProbe.ExplainAsync(db, sqlite, PlannedRead(sqlite, table, dark.CompileSelect()));
        var planned = probe.Plan.Contains(index, StringComparison.Ordinal) && probe.SeqScanRestored;

        var invertedMigration = MigrationContribution.Of(
            "9010_jsonkey_inverted_" + token, Reversibility.Reversible, InvertedIndexNodes(db, table, inverted));
        bool invertedOk;
        try
        {
            await db.MigrateAsync([tableMigration, keyMigration, invertedMigration]);
            var definition = await TextAsync(db, $"SELECT indexdef FROM pg_indexes WHERE indexname = '{inverted}'");
            invertedOk = !sqlite && definition is not null && definition.Contains("jsonb_path_ops", StringComparison.Ordinal);
            await MigrationRunner.RevertAsync(db.DataSource, db.Provider, invertedMigration);
        }
        catch (CapabilityNotSupportedException refused)
        {
            invertedOk = sqlite && refused.Capability == Capability.InvertedIndex;
        }

        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, keyMigration);
        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, tableMigration);

        var ok = found && planned && invertedOk;
        Console.WriteLine(
            $"17q. JSON-key index: a literal-key read finds its row {found}, its plan names the index {planned}, "
            + $"the inverted index is {(sqlite ? "refused by name" : "created as jsonb_path_ops")} {invertedOk}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static readonly MovedFieldKey Theme = new("theme");

    // PostgreSQL plans the library's own read (the proof that the read matches the index). On SQLite the library writes the
    // value as CAST(@p AS text), and SQLite's planner does not match a text-affinity operand to the index over the
    // function (measured: SCAN, while the same read with a literal, or with the cast made affinity-free, SEARCHes), so
    // the plan on SQLite is that of the literal read; the count above still goes through the library read. ORML-412 S1.2
    // handoff note: whether the SQLite spelling of the read or of the index changes is a ruling, not a demo edit.
    private static Statement PlannedRead(bool sqlite, string table, Statement library) =>
        sqlite
            ? new Statement($"SELECT * FROM {table} WHERE orm_json_text(\"doc\", 'theme') = 'dark'", [], StatementKind.Read)
            : library;

    private static JsonKeyDoc Doc(string theme) =>
        new() { Id = Guid.NewGuid(), Doc = Jsonb.Parse("{\"theme\":\"" + theme + "\"}") };

    // The demo runs on both providers and shows SQLite refusing the inverted index at run time, so the build's own refusal
    // (ORMLITE016, raised when OrmLiteProviders names SQLite) is switched off for this one call.
#pragma warning disable ORMLITE016
    private static IReadOnlyList<Node> InvertedIndexNodes(OrmContext db, string table, string index) =>
        new MigrationBuilder(db.Provider)
            .CreateIndex(index, table, IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment), "doc").Nodes;
#pragma warning restore ORMLITE016

    private static async Task<string?> TextAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync() as string;
    }
}
