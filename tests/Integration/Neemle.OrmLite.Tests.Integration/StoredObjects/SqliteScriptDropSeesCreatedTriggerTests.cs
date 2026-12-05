// §803 reviewer test of ORML-288 (FULL, round 2), amended through the held-test route by ORML-406 (the documented
// Script planning limit). Provenance: item ORML-288, pass FULL, round 2; held (§803.8) for ORML-406, which chose to
// document the limit rather than plan a Script child by child (that needs a change of the planner contract in
// src/Runtime). The original case, which asserted that the drop sees the trigger, is now the pin of the documented
// behaviour, and a second case pins the way out the documentation names (the drop in a later operation of the unit).
// Witness: a DropTrigger after the RawSql that creates its trigger in one Script plans nothing (ifExists) or fails with
// "has no trigger" (without), because a Script plans every child before any statement runs; the same drop as a later
// operation of the unit sees it.
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

// A DropTrigger inside a Script names a trigger that a RawSql earlier in the same Script creates. Script planning
// plans every child before any statement executes, so the drop finds no trigger in the catalogue (docs/migrations.md,
// "Drop a trigger or a function"); a drop placed as a later operation of the unit is planned after the earlier one ran.
public sealed class SqliteScriptDropSeesCreatedTriggerTests
{
    private static OrmLiteOptions Options(SqliteFiles files, string name) =>
        new() { Provider = "sqlite", Path = files.Path(name) };

    private static DbDataSource Source(SqliteFiles files, string name) =>
        SqliteProviderFactory.Instance.CreateDataSource(Options(files, name), DbLaneKind.Request);

    private static ISqlProvider Provider(SqliteFiles files, string name) =>
        SqliteProviderFactory.Instance.CreateProvider(Options(files, name));

    private static CreateTable CreateA() => new("a",
    [
        new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true),
    ]);

    private static async Task<long> TriggerCountAsync(SqliteFiles files, string name, string trigger)
    {
        await using var connection = new SqliteConnection("Data Source=" + files.Path(name) + ";Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_schema WHERE type = 'trigger' AND name = '" + trigger + "'";
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private const string Create = "CREATE TRIGGER tr_s AFTER INSERT ON a BEGIN SELECT 1; END";

    [Theory(
        DisplayName = "a DropTrigger later in a Script is planned before the RawSql of that Script that creates the "
        + "trigger runs: with ifExists it drops nothing, without it fails by name and the Script changes nothing, "
        + "on SQLite")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Drop_in_a_script_does_not_see_the_trigger_the_script_creates(bool ifExists)
    {
        using var files = new SqliteFiles();
        var source = Source(files, "script.db");
        var provider = Provider(files, "script.db");
        await MigrationRunner.ApplyAsync(source, provider, [CreateA()]);

        var script = new Script(NodeList.Of(new Node[]
        {
            new RawSql(provider.Id, Create),
            new DropTrigger("a", "tr_s", ifExists),
        }));
        if (ifExists)
        {
            await MigrationRunner.ApplyAsync(source, provider, [script]);
            Assert.Equal(1L, await TriggerCountAsync(files, "script.db", "tr_s"));
        }
        else
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
                () => MigrationRunner.ApplyAsync(source, provider, [script]));
            Assert.Contains("table 'a' has no trigger named 'tr_s'", refusal.Message, StringComparison.Ordinal);
            Assert.Equal(0L, await TriggerCountAsync(files, "script.db", "tr_s"));
        }
    }

    [Theory(
        DisplayName = "a DropTrigger as a later operation of the unit drops the trigger an earlier RawSql created, "
        + "with ifExists true and false, on SQLite")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Drop_in_a_later_operation_sees_the_trigger_an_earlier_one_created(bool ifExists)
    {
        using var files = new SqliteFiles();
        var source = Source(files, "later.db");
        var provider = Provider(files, "later.db");
        await MigrationRunner.ApplyAsync(source, provider, [CreateA()]);

        await MigrationRunner.ApplyAsync(
            source, provider, [new RawSql(provider.Id, Create), new DropTrigger("a", "tr_s", ifExists)]);

        Assert.Equal(0L, await TriggerCountAsync(files, "later.db", "tr_s"));
    }
}
