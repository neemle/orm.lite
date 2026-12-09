using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

internal sealed record ValueSemanticsExpectation(
    string L2Outcome,
    string L4aCatalogue,
    string L4aRow,
    string L4bOutcome);

internal sealed class AlterColumnValueSemanticsScenario(
    DbDataSource source,
    ISqlProvider provider,
    string typeQuery,
    string defaultQuery,
    ValueSemanticsExpectation expected)
{
    private const string L9Violation =
        "the migration leaves 1 row(s) that violate a foreign key, the first in table 'fk_child' (row 1) against 'fk_owner'; nothing was changed.";

    private int _version;
    private string _lastVersion = "";

    private Task RunAsync(Action<MigrationBuilder> up)
    {
        var builder = new MigrationBuilder(provider);
        up(builder);
        _lastVersion = "9" + (++_version).ToString("D3", CultureInfo.InvariantCulture) + "_value_semantics";
        var contribution = MigrationContribution.Of(
            _lastVersion,
            Reversibility.Irreversible,
            builder.Nodes);
        return MigrationRunner.RunAsync(source, provider, [contribution]);
    }

    private Task AlterAsync(string table, string column, Action<ColumnAlteration> change) =>
        RunAsync(b => b.AlterColumn(table, column, change));

    public async Task L2_stale_int32_from_on_an_int64_column_Async()
    {
        await RunAsync(b => b
            .CreateTable("l2", t => t.Column("id", ColumnType.Int64, false, true).Column("v", ColumnType.Int64))
            .InsertData("l2", ["id", "v"], [1L, 9007199254740993L]));
        var seed = await ScalarAsync("SELECT v FROM l2");
        Pin("L2 seed", "9007199254740993 Int64", Long(seed).ToString(CultureInfo.InvariantCulture) + " " + seed!.GetType().Name);

        var refusal = await Record.ExceptionAsync(() => AlterAsync("l2", "v", c => c.ChangeType(ColumnType.Int32, ColumnType.Double)));

        var verdict = refusal is null ? "applied" : "refused: " + refusal.Message;
        var type = await TypeAsync("l2", "v");
        var read = await ScalarAsync("SELECT v FROM l2");
        var value = Long(read).ToString(CultureInfo.InvariantCulture);
        Pin("L2", expected.L2Outcome, $"{verdict}; type={type}; value={value}; clr={read!.GetType().Name}");
    }

    public async Task L4a_bool_default_on_a_text_column_Async()
    {
        await RunAsync(b => b.CreateTable("l4a", t => t.Column("id", ColumnType.Int64, false, true).Column("t", ColumnType.Text)));

        await AlterAsync("l4a", "t", c => c.SetDefault(true));

        Pin("L4a catalogue", expected.L4aCatalogue, await DefaultAsync("l4a", "t"));
        await ExecAsync("INSERT INTO l4a (id) VALUES (1)");
        var row = await ScalarAsync("SELECT t FROM l4a WHERE id = 1");
        Assert.IsType<string>(row);
        Pin("L4a row", expected.L4aRow, Text(row, "NULL"));
    }

    public async Task L4b_text_default_on_an_integer_column_Async()
    {
        await RunAsync(b => b
            .CreateTable("l4b", t => t.Column("id", ColumnType.Int64, false, true).Column("n", ColumnType.Int32))
            .InsertData("l4b", ["id", "n"], [1L, 5]));
        var recorded = await CountAsync("SELECT count(*) FROM schema_migrations");

        var refusal = await Record.ExceptionAsync(() => AlterAsync("l4b", "n", c => c.SetDefault("abc")));

        await ExecAsync("INSERT INTO l4b (id) VALUES (2)");
        var verdict = refusal is null ? "accepted" : "refused " + Refusal(refusal);
        var row = Text(await ScalarAsync("SELECT n FROM l4b WHERE id = 2"), "NULL");
        var migrations = await CountAsync("SELECT count(*) FROM schema_migrations") - recorded;
        Pin(
            "L4b",
            expected.L4bOutcome,
            $"{verdict}; default={await DefaultAsync("l4b", "n")}; row={row}; seeded={Long(await ScalarAsync("SELECT n FROM l4b WHERE id = 1"))}; recorded={migrations}");
    }

    public async Task L9_noop_change_passes_and_leaves_the_tables_identical_Async()
    {
        await CreateForeignKeyFixtureAsync();
        var before = await FixtureStateAsync();

        Pin("L9 control plan", "0 statements", await PlannedAsync() + " statements");
        await AlterAsync("fk_plain", "n", NoopChange);

        Pin("L9 control state", before, await FixtureStateAsync());
        Pin("L9 control recorded", "1", (await RecordedAsync()).ToString(CultureInfo.InvariantCulture));
    }

    public async Task L9_noop_change_over_an_unrelated_violation_fails_the_unit_Async()
    {
        await CreateForeignKeyFixtureAsync();
        await ExecAsync("PRAGMA foreign_keys = OFF; INSERT INTO fk_child (id, owner_id) VALUES (1, 99)");
        Pin("L9 violation seed", "1", (await CountAsync("SELECT count(*) FROM pragma_foreign_key_check")).ToString(CultureInfo.InvariantCulture));
        var before = await FixtureStateAsync();

        Pin("L9 violation plan", "0 statements", await PlannedAsync() + " statements");
        var refusal = await Record.ExceptionAsync(() => AlterAsync("fk_plain", "n", NoopChange));

        var failure = Assert.IsType<InvalidOperationException>(refusal);
        Pin("L9 violation message", L9Violation, failure.Message);
        Pin("L9 violation state", before, await FixtureStateAsync());
        Pin("L9 violation recorded", "0", (await RecordedAsync()).ToString(CultureInfo.InvariantCulture));
        Pin("L9 violation still there", "1", (await CountAsync("SELECT count(*) FROM pragma_foreign_key_check")).ToString(CultureInfo.InvariantCulture));
    }

    private async Task CreateForeignKeyFixtureAsync()
    {
        await RunAsync(b => b
            .CreateTable("fk_owner", t => t.Column("id", ColumnType.Int64, false, true))
            .CreateTable("fk_child", t => t.Column("id", ColumnType.Int64, false, true).Column("owner_id", ColumnType.Int64, false))
            .CreateTable("fk_plain", t => t.Column("id", ColumnType.Int64, false, true).Column("n", ColumnType.Int32))
            .AddForeignKey("fk_child_owner", "fk_child", "owner_id", "fk_owner", "id")
            .InsertData("fk_plain", ["id", "n"], [1L, 4], [2L, 5]));
    }

    private static void NoopChange(ColumnAlteration change) => change.ChangeType(ColumnType.Int32, ColumnType.Int64);

    private Task<long> RecordedAsync() =>
        CountAsync($"SELECT count(*) FROM schema_migrations WHERE version = '{_lastVersion}'");

    private async Task<int> PlannedAsync()
    {
        var node = new MigrationBuilder(provider).AlterColumn("fk_plain", "n", NoopChange).Nodes[0];
        await using var connection = source.CreateConnection();
        await connection.OpenAsync();
        await using var unit = await provider.Planner!.BeginUnitAsync(connection, [node], CancellationToken.None);
        await using var transaction = await connection.BeginTransactionAsync();
        var planned = await unit.PlanAsync(node, transaction, CancellationToken.None);
        await transaction.RollbackAsync();
        return planned.Count;
    }

    private async Task<string> FixtureStateAsync()
    {
        var sql = await ColumnAsync("SELECT sql FROM sqlite_master WHERE name IN ('fk_owner', 'fk_child', 'fk_plain') ORDER BY name");
        var owners = await ColumnAsync("SELECT id FROM fk_owner ORDER BY id");
        var children = await ColumnAsync("SELECT id || ':' || owner_id FROM fk_child ORDER BY id");
        var plain = await ColumnAsync("SELECT id || ':' || n FROM fk_plain ORDER BY id");
        return string.Join("|", sql) + "#" + string.Join(",", owners) + "#" + string.Join(",", children) + "#" + string.Join(",", plain);
    }

    private static string Refusal(Exception refusal)
    {
        for (Exception? at = refusal; at is not null; at = at.InnerException)
            if (at is DbException { SqlState: { } state }) return "SQLSTATE " + state;
        return refusal.GetType().Name + ": " + refusal.Message;
    }

    private static void Pin(string finding, string expectedText, string observed) =>
        Assert.True(string.Equals(expectedText, observed, StringComparison.Ordinal), $"{finding}: expected <{expectedText}> but observed <{observed}>");

    private static string Text(object? value, string absent) =>
        value is null ? absent : Convert.ToString(value, CultureInfo.InvariantCulture) ?? absent;

    private static long Long(object? value) => Convert.ToInt64(value, CultureInfo.InvariantCulture);

    private async Task<string> TypeAsync(string table, string column) =>
        ((string?)await ScalarAsync(string.Format(CultureInfo.InvariantCulture, typeQuery, table, column)) ?? "").ToLowerInvariant();

    private async Task<string> DefaultAsync(string table, string column) =>
        Text(await ScalarAsync(string.Format(CultureInfo.InvariantCulture, defaultQuery, table, column)), "none");

    private async Task<long> CountAsync(string sql) => Long(await ScalarAsync(sql));

    private async Task<T> WithCommandAsync<T>(string sql, Func<DbCommand, Task<T>> run)
    {
        await using var connection = source.CreateConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await run(command);
    }

    private Task<object?> ScalarAsync(string sql) =>
        WithCommandAsync<object?>(sql, async command =>
        {
            var value = await command.ExecuteScalarAsync();
            return value is DBNull ? null : value;
        });

    private Task<List<string>> ColumnAsync(string sql) =>
        WithCommandAsync(sql, async command =>
        {
            await using var reader = await command.ExecuteReaderAsync();
            var values = new List<string>();
            while (await reader.ReadAsync()) values.Add(Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? "NULL");
            return values;
        });

    private Task<int> ExecAsync(string sql) => WithCommandAsync(sql, command => command.ExecuteNonQueryAsync());
}
