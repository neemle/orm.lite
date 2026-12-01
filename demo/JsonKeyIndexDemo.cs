using System.Data.Common;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17n: a migration indexes one member of a JSON document, and a read that filters on that member is planned
// against the index on both providers (SQLite: EXPLAIN QUERY PLAN; PostgreSQL: the catalog and a plan with sequential
// scans switched off in the demo's own session). Then an inverted index for containment: PostgreSQL creates a GIN index
// (jsonb_path_ops), while SQLite has none and refuses the migration by name before any statement of it runs.
internal static class JsonKeyIndexDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var sqlite = db.Provider.Id == "sqlite";
        var token = Guid.NewGuid().ToString("N")[..8];
        var table = "jsonkey_docs_" + token;
        var index = "ix_jsonkey_theme_" + token;
        var inverted = "ix_jsonkey_all_" + token;

        var tableMigration = MigrationContribution.Of(
            "9004_jsonkey_table_" + token, Reversibility.Reversible,
            new MigrationBuilder(db.Provider).CreateTable(table, t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("doc", ColumnType.Json)).Nodes);
        var keyMigration = MigrationContribution.Of(
            "9005_jsonkey_index_" + token, Reversibility.Reversible,
            new MigrationBuilder(db.Provider).CreateIndex(index, table, IndexTerm.JsonKeyOf("doc", "theme")).Nodes);
        await db.MigrateAsync([tableMigration, keyMigration]);
        await ExecuteAsync(db, $"INSERT INTO {table} (id, doc) VALUES (1, '{{\"theme\":\"dark\"}}'), (2, '{{\"theme\":\"light\"}}')");

        var read = sqlite ? "orm_json_text(doc, 'theme') = 'dark'" : "(doc ->> 'theme') = 'dark'";
        var found = await ScalarAsync(db, $"SELECT count(*) FROM {table} WHERE {read}") == 1;
        var planned = (await PlanAsync(db, sqlite, $"SELECT id FROM {table} WHERE {read}")).Contains(index, StringComparison.Ordinal);

        var invertedMigration = MigrationContribution.Of(
            "9006_jsonkey_inverted_" + token, Reversibility.Reversible, InvertedIndexNodes(db, table, inverted));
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
            $"17n. JSON-key index: a literal-key read finds its row {found}, its plan names the index {planned}, "
            + $"the inverted index is {(sqlite ? "refused by name" : "created as jsonb_path_ops")} {invertedOk}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    // The demo runs on both providers and shows SQLite refusing the inverted index at run time, so the build's own refusal
    // (ORMLITE016, raised when OrmLiteProviders names SQLite) is switched off for this one call.
#pragma warning disable ORMLITE016
    private static IReadOnlyList<Node> InvertedIndexNodes(OrmContext db, string table, string index) =>
        new MigrationBuilder(db.Provider)
            .CreateIndex(index, table, IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment), "doc").Nodes;
#pragma warning restore ORMLITE016

    private static async Task ExecuteAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string?> TextAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync() as string;
    }

    private static async Task<string> PlanAsync(OrmContext db, bool sqlite, string select)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        if (!sqlite)
        {
            await using var off = connection.CreateCommand();
            off.CommandText = "SET enable_seqscan = off";
            await off.ExecuteNonQueryAsync();
        }
        await using var command = connection.CreateCommand();
        command.CommandText = (sqlite ? "EXPLAIN QUERY PLAN " : "EXPLAIN ") + select;
        var plan = new System.Text.StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) plan.Append(reader.GetValue(sqlite ? 3 : 0)).Append('\n');
        return plan.ToString();
    }
}
