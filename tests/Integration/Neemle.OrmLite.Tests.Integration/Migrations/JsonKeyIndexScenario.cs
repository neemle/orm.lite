using System.Data.Common;
using System.Text.Json;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-289 on a real engine: the JSON-key indexes a host writes with IndexTerm.JsonKeyOf, run by the runner, read back
// through the engine's own catalog and plan, then dropped by the derived Down. The engine class passes in only what
// differs: the source, the provider and whether the engine is SQLite. Connections come from the library's own source, so
// SQLite's connection functions are registered (an index over them cannot be written by a plain connection).
internal sealed class JsonKeyIndexScenario(DbDataSource source, ISqlProvider provider, bool sqlite)
{
    // Keys that are plain characters inside the quoted literal: a quote, a backslash, a dollar tag, a closing parenthesis,
    // a comment opener, a semicolon, a placeholder look-alike, a newline, a percent sign and non-BMP text.
    internal static readonly string[] OddKeys =
    [
        "a'b", "a\\b", "100%", "a@b", "a?b", "$1", "line\nbreak", "a)b", "a--b", "a;b", "$orm$", "x'$orm$;--)", "\U0001F600 key",
    ];

    private sealed class DocsTable : Migration
    {
        public override void Up(MigrationBuilder b) => b.CreateTable("docs", t => t
            .Column("id", ColumnType.Int64, false, true)
            .Column("doc", ColumnType.Json));
    }

    private sealed class TextIndex : Migration
    {
        public override void Up(MigrationBuilder b) => b.CreateIndex("ix_docs_theme", "docs", IndexTerm.JsonKeyOf("doc", "theme"));
    }

    private sealed class TypedIndexes : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateIndex("ix_docs_size", "docs", IndexTerm.JsonKeyOf("doc", "size", JsonValueOrder.Number))
            .CreateIndex("ix_docs_on", "docs", IndexTerm.JsonKeyOf("doc", "on", JsonValueOrder.Boolean));
    }

    private sealed class OddIndexes : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            for (var i = 0; i < OddKeys.Length; i++)
                b.CreateIndex("ix_odd_" + i, "docs", IndexTerm.JsonKeyOf("doc", OddKeys[i]));
        }
    }

    private sealed class NumberUnit : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Json))
            .CreateIndex("ix_marker", "marker", IndexTerm.JsonKeyOf("x", "size", JsonValueOrder.Number));
    }

    private static readonly MigrationContribution Table =
        MigrationContribution.For<DocsTable>("0001_docs", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution Text =
        MigrationContribution.For<TextIndex>("0002_text_index", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution Typed =
        MigrationContribution.For<TypedIndexes>("0003_typed_indexes", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution Odd =
        MigrationContribution.For<OddIndexes>("0004_odd_indexes", Reversibility.Reversible, overridesDown: false);

    private static readonly MigrationContribution Refused =
        MigrationContribution.For<NumberUnit>("0005_number_unit", Reversibility.Reversible, overridesDown: false);

    public async Task RunAsync()
    {
        await MigrationRunner.RunAsync(source, provider, [Table, Text]);
        await InsertAsync(1, """{"theme":"dark","size":3,"on":true}""");
        await InsertAsync(2, """{"theme":"light","size":4,"on":false}""");

        await AssertTextIndexAsync();
        if (sqlite) await AssertTypedIndexesOnSqliteAsync();
        else await AssertTypedIndexesRefusedAsync();
        await AssertOddKeysAsync();

        await MigrationRunner.RevertAsync(source, provider, Text);
        Assert.Null(await DefinitionAsync("ix_docs_theme"));
    }

    private async Task AssertTextIndexAsync()
    {
        var definition = await DefinitionAsync("ix_docs_theme");
        Assert.NotNull(definition);
        Assert.Contains("theme", definition);
        Assert.Contains(sqlite ? "orm_json_text" : "->>", definition);

        var plan = await PlanAsync("SELECT id FROM docs WHERE " + ReadOf("theme", "'dark'", JsonValueOrder.Text));
        Assert.Contains("ix_docs_theme", plan);
        Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM docs WHERE " + ReadOf("theme", "'dark'", JsonValueOrder.Text)));
    }

    // SQLite never uses an expression index for a key that is a bound parameter (the Db.JsonKeyEquals form); the documented
    // fact is pinned so that a future change of that read shows up here.
    private async Task AssertBoundKeyNotUsingTheIndexAsync()
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN SELECT id FROM docs WHERE orm_json_text(doc, @k) = 'dark'";
        var key = command.CreateParameter();
        key.ParameterName = "@k";
        key.Value = "theme";
        command.Parameters.Add(key);
        var plan = new System.Text.StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) plan.Append(reader.GetValue(3)).Append('\n');
        Assert.DoesNotContain("ix_docs_theme", plan.ToString());
    }

    private async Task AssertTypedIndexesOnSqliteAsync()
    {
        await AssertBoundKeyNotUsingTheIndexAsync();
        await MigrationRunner.RunAsync(source, provider, [Table, Text, Typed]);

        Assert.Contains("orm_json_number", await DefinitionAsync("ix_docs_size"));
        Assert.Contains("orm_json_boolean", await DefinitionAsync("ix_docs_on"));
        Assert.Contains("ix_docs_size", await PlanAsync("SELECT id FROM docs WHERE " + ReadOf("size", "3", JsonValueOrder.Number)));
        Assert.Contains("ix_docs_on", await PlanAsync("SELECT id FROM docs WHERE " + ReadOf("on", "1", JsonValueOrder.Boolean)));
        Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM docs WHERE " + ReadOf("size", "3", JsonValueOrder.Number)));

        await MigrationRunner.RevertAsync(source, provider, Typed);
        Assert.Null(await DefinitionAsync("ix_docs_size"));
        Assert.Null(await DefinitionAsync("ix_docs_on"));
    }

    // The typed read is not an immutable expression on PostgreSQL, so the unit is refused by name before any statement.
    private async Task AssertTypedIndexesRefusedAsync()
    {
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, [Table, Text, Refused]));

        var error = Assert.IsType<CapabilityNotSupportedException>(refusal);
        Assert.Equal(Capability.TypedJsonKeyIndex, error.Capability);
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '0005_number_unit'"));
        Assert.NotNull(await Record.ExceptionAsync(() => ScalarAsync("SELECT count(*) FROM marker")));
    }

    // AC6: every odd key is one quoted literal: the index is created, listed in the catalog, found by a read, dropped.
    private async Task AssertOddKeysAsync()
    {
        await MigrationRunner.RunAsync(source, provider, [Table, Text, Odd]);

        Assert.Equal(
            (long)OddKeys.Length,
            await ScalarAsync("SELECT count(*) FROM " + (sqlite ? "sqlite_master WHERE type = 'index' AND substr(name, 1, 7) = 'ix_odd_'"
                : "pg_indexes WHERE substr(indexname, 1, 7) = 'ix_odd_'")));
        for (var i = 0; i < OddKeys.Length; i++)
        {
            await InsertAsync(100 + i, JsonSerializer.Serialize(new Dictionary<string, string> { [OddKeys[i]] = "v" + i }));
            Assert.Equal(1L, await ScalarAsync(
                "SELECT count(*) FROM docs WHERE " + ReadOf(OddKeys[i], "'v" + i + "'", JsonValueOrder.Text)));
        }

        await MigrationRunner.RevertAsync(source, provider, Odd);
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM " + (sqlite ? "sqlite_master WHERE type = 'index' AND substr(name, 1, 7) = 'ix_odd_'"
            : "pg_indexes WHERE substr(indexname, 1, 7) = 'ix_odd_'")));
    }

    // The read an index over the key serves, as the provider writes it for a literal key.
    private string ReadOf(string key, string value, JsonValueOrder order)
    {
        var literal = "'" + key.Replace("'", "''") + "'";
        var text = sqlite ? "orm_json_text(doc, " + literal + ")" : "(doc ->> " + literal + ")";
        var read = (sqlite, order) switch
        {
            (true, JsonValueOrder.Number) => "orm_json_number(" + text + ")",
            (true, JsonValueOrder.Boolean) => "orm_json_boolean(" + text + ")",
            _ => text,
        };
        return read + " = " + value;
    }

    internal async Task<long> ScalarAsync(string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task InsertAsync(long id, string json)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO docs (id, doc) VALUES (" + id + ", '" + json.Replace("'", "''") + "')";
        await command.ExecuteNonQueryAsync();
    }

    internal async Task<string?> DefinitionAsync(string index)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sqlite
            ? "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '" + index + "'"
            : "SELECT indexdef FROM pg_indexes WHERE indexname = '" + index + "'";
        return (await command.ExecuteScalarAsync()) as string;
    }

    // The plan of a read: SQLite's EXPLAIN QUERY PLAN, and on PostgreSQL the plan with sequential scans switched off in
    // this session only (a small table would otherwise be scanned whatever indexes it has).
    internal async Task<string> PlanAsync(string select)
    {
        await using var connection = await source.OpenConnectionAsync();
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
