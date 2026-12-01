// §803 reviewer test of ORML-288 (FULL, round 2), admitted as written; the only edit is this header.
// Provenance: item ORML-288, pass FULL, round 2.
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

public sealed class SqliteScriptDoubleDropTests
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

    [Fact(DisplayName = "two DropTrigger of one trigger in one Script: the second is a no-op with ifExists, on SQLite")]
    public async Task Second_drop_of_same_trigger_in_script_is_a_no_op()
    {
        using var files = new SqliteFiles();
        var source = Source(files, "double.db");
        var provider = Provider(files, "double.db");
        await MigrationRunner.ApplyAsync(source, provider, [CreateA()]);
        await MigrationRunner.ApplyAsync(source, provider,
            [new RawSql(provider.Id, "CREATE TRIGGER tr_d AFTER INSERT ON a BEGIN SELECT 1; END")]);

        var script = new Script(NodeList.Of(new Node[]
        {
            new DropTrigger("a", "tr_d"),
            new DropTrigger("a", "tr_d"),
        }));
        await MigrationRunner.ApplyAsync(source, provider, [script]);

        Assert.Equal(0L, await TriggerCountAsync(files, "double.db", "tr_d"));
    }
}
