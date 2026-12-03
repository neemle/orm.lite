using System.Data.Common;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.CustomFieldTests;

/// <summary>
/// ORML-311 on real SQLite: the two connection functions the custom-field queries call, orm_json_field and orm_json_instant,
/// answered directly (the shared suite reaches them only through a query over a table): a value by the kind it must be, NULL for
/// everything else, a NULL argument and a document that is no object, and the integer microseconds of an instant.
/// </summary>
public sealed class SqliteCustomFieldFunctionTests(SqliteEngine engine) : EngineTests<SqliteEngine>(engine)
{
    private async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = await Db.DataSource.OpenConnectionAsync();
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();
        return value is DBNull ? null : value;
    }

    [SkippableTheory(DisplayName = "ORML-311 AC2 orm_json_field returns the value by its kind: text, a double, 1 or 0, integer microseconds, 1 for present; NULL for another kind, JSON null and an absent key")]
    [InlineData("{\"v\":\"x\"}", "text", "x")]
    [InlineData("{\"v\":5}", "text", null)]
    [InlineData("{\"v\":5.5}", "number", 5.5d)]
    [InlineData("{\"v\":\"5\"}", "number", null)]
    [InlineData("{\"v\":true}", "boolean", 1L)]
    [InlineData("{\"v\":false}", "boolean", 0L)]
    [InlineData("{\"v\":1}", "boolean", null)]
    [InlineData("{\"v\":\"2026-01-02T01:04:05.1234567Z\"}", "instant", 1767315845123457L)]
    [InlineData("{\"v\":\"2026-01-02T03:04:05+02:00\"}", "instant", 1767315845000000L)]
    [InlineData("{\"v\":\"2026-01-02T01:04:05\"}", "instant", null)]
    [InlineData("{\"v\":\"2026-02-30T01:04:05Z\"}", "instant", null)]
    [InlineData("{\"v\":3}", "instant", null)]
    [InlineData("{\"v\":0}", "present", 1L)]
    [InlineData("{\"v\":[]}", "present", 1L)]
    [InlineData("{\"v\":null}", "present", null)]
    [InlineData("{\"w\":1}", "present", null)]
    [InlineData("{\"v\":1}", "unknown", null)]
    [InlineData("[1]", "present", null)]
    [InlineData("\"v\"", "text", null)]
    public async Task A_field_is_read_by_its_kind(string document, string kind, object? expected)
    {
        var actual = await ScalarAsync($"SELECT orm_json_field('{document}', 'v', '{kind}')");

        Assert.Equal(expected, actual);
    }

    [SkippableFact(DisplayName = "ORML-311 AC2 a NULL document, field or kind is NULL, and orm_json_instant of NULL or of a text that is no instant is NULL")]
    public async Task A_null_argument_is_null()
    {
        Assert.Null(await ScalarAsync("SELECT orm_json_field(NULL, 'v', 'text')"));
        Assert.Null(await ScalarAsync("SELECT orm_json_field('{\"v\":1}', NULL, 'number')"));
        Assert.Null(await ScalarAsync("SELECT orm_json_field('{\"v\":1}', 'v', NULL)"));
        Assert.Null(await ScalarAsync("SELECT orm_json_instant(NULL)"));
        Assert.Null(await ScalarAsync("SELECT orm_json_instant('not a date')"));
        Assert.Equal(1767315845123457L, await ScalarAsync("SELECT orm_json_instant('2026-01-02T01:04:05.1234567+00:00')"));
    }

    [SkippableFact(DisplayName = "ORML-311 the functions are deterministic, so SQLite accepts them in an index expression")]
    public async Task The_functions_are_deterministic()
    {
        await ScalarAsync("CREATE INDEX it_cf_probe ON it_custom_docs (orm_json_field(fields, 'v', 'number'))");

        Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'it_cf_probe'"));
        await ScalarAsync("DROP INDEX it_cf_probe");
    }
}
