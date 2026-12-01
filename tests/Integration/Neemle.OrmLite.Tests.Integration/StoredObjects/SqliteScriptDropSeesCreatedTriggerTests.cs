// §803 reviewer test of ORML-288 (FULL, round 2), admitted as written; the only edits are this header and the Skip.
// Provenance: item ORML-288, pass FULL, round 2. HELD (§803.8): ORML-406; allow-listed in tests/integration-allowlist.txt.
// Witness: a DropTrigger after the RawSql that creates its trigger in one Script planned nothing (ifExists) or failed with "has no trigger" (without), because a Script plans every child before any statement runs.
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

// A DropTrigger inside a Script names a trigger that a RawSql earlier in the same Script creates. Script planning
// plans every child before any statement executes, so the drop finds no trigger in the catalogue.
public sealed class SqliteScriptDropSeesCreatedTriggerTests
{
    private const string Held = "HELD (§803.8): ORML-406 owes a SQLite trigger drop that sees what an earlier statement of its Script created.";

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

    [Theory(Skip = Held, DisplayName = "a DropTrigger later in a Script drops the trigger an earlier RawSql of that Script created, with ifExists true and false, on SQLite")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Drop_sees_trigger_created_earlier_in_script(bool ifExists)
    {
        using var files = new SqliteFiles();
        var source = Source(files, "script.db");
        var provider = Provider(files, "script.db");
        await MigrationRunner.ApplyAsync(source, provider, [CreateA()]);

        var script = new Script(NodeList.Of(new Node[]
        {
            new RawSql(provider.Id, "CREATE TRIGGER tr_s AFTER INSERT ON a BEGIN SELECT 1; END"),
            new DropTrigger("a", "tr_s", ifExists),
        }));
        await MigrationRunner.ApplyAsync(source, provider, [script]);

        Assert.Equal(0L, await TriggerCountAsync(files, "script.db", "tr_s"));
    }
}
