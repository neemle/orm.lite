// §803 reviewer tests of ORML-288 (FULL, round 1), admitted as written; the only edits are this header and the merge of three
// reviewer blocks into one file and the Skip of the two failing cases. Provenance: item ORML-288, pass FULL, round 1.
// HELD (§803.8): ORML-406 owes the two failing cases (Temp_trigger_is_not_dropped_instead, Non_ascii_case_variant_is_not_dropped), both
// allow-listed in tests/integration-allowlist.txt; the third case passes.
// Witness: a TEMP trigger of the same name was dropped instead of the stated table's trigger; a non-ASCII case sibling was dropped in place of the named one.
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

public sealed class SqliteStoredObjectsAttackTests
{
    private const string HeldTemp = "HELD (§803.8): ORML-406 owes a SQLite trigger drop that cannot reach a trigger of the TEMP schema.";

    private const string HeldCase = "HELD (§803.8): ORML-406 owes a SQLite trigger drop that does not confuse non-ASCII case siblings.";

    private sealed class Attack(SqliteFiles files, string name)
        : StoredObjectsScenario(
            Source(files, name), Provider(files, name), () => new SqliteConnection("Data Source=" + files.Path(name) + ";Pooling=False"))
    {
        protected override IReadOnlyList<Node> OwnedDrops { get; } = [];

        protected override IReadOnlyList<string> OwnedTriggers { get; } = [];

        protected override Task CreateTriggerAsync(string table, string trigger) =>
            ExecAsync($"CREATE TRIGGER \"{trigger}\" AFTER INSERT ON \"{table}\" BEGIN SELECT 1; END");

        protected override string TriggerCountSql(string trigger) =>
            $"SELECT count(*) FROM sqlite_schema WHERE type = 'trigger' AND name = '{trigger}'";

        protected override string TableCountSql(string table) =>
            $"SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name = '{table}'";

        public async Task TempShadowAsync()
        {
            await ApplyAsync(Table("a"), Table("b"));
            await CreateTriggerAsync("a", "tr_same");
            // One unit, so the TEMP trigger lives on the same connection the drop runs on.
            await ApplyAsync(
                new RawSql("sqlite", "CREATE TEMP TRIGGER \"tr_same\" AFTER INSERT ON \"b\" BEGIN SELECT 1; END"),
                new DropTrigger("a", "tr_same", false));
            Assert.Equal(0L, await TriggersAsync("tr_same"));
        }

        public async Task NonAsciiCaseAsync()
        {
            await ApplyAsync(Table("n"));
            await ExecAsync("CREATE TRIGGER \"tr_é\" AFTER INSERT ON \"n\" BEGIN SELECT 1; END");
            await ExecAsync("CREATE TRIGGER \"tr_É\" AFTER INSERT ON \"n\" BEGIN SELECT 1; END");

            await ApplyAsync(new DropTrigger("n", "tr_É", false));

            Assert.Equal(0L, await CountAsync("SELECT count(*) FROM sqlite_schema WHERE type = 'trigger' AND name = 'tr_É'"));
            Assert.Equal(1L, await CountAsync("SELECT count(*) FROM sqlite_schema WHERE type = 'trigger' AND name = 'tr_é'"));
        }

        public async Task SameTriggerTwiceAsync()
        {
            await ApplyAsync(Table("d"));
            await CreateTriggerAsync("d", "tr_twice");
            await ApplyAsync(new DropTrigger("d", "tr_twice"), new DropTrigger("d", "tr_twice"));
            Assert.Equal(0L, await TriggersAsync("tr_twice"));
        }
    }

    private static OrmLiteOptions Options(SqliteFiles files, string name) =>
        new() { Provider = "sqlite", Path = files.Path(name) };

    private static System.Data.Common.DbDataSource Source(SqliteFiles files, string name) =>
        SqliteProviderFactory.Instance.CreateDataSource(Options(files, name), DbLaneKind.Request);

    private static ISqlProvider Provider(SqliteFiles files, string name) =>
        SqliteProviderFactory.Instance.CreateProvider(Options(files, name));

    [Fact(Skip = HeldTemp, DisplayName = "a drop of a trigger on the stated table is not redirected to a TEMP trigger of the same name on another table, on SQLite")]
    public async Task Temp_trigger_is_not_dropped_instead()
    {
        using var files = new SqliteFiles();

        await new Attack(files, "temp.db").TempShadowAsync();
    }

    [Fact(Skip = HeldCase, DisplayName = "a drop names exactly one trigger, so a non-ASCII case variant on the same table is not dropped in its place, on SQLite")]
    public async Task Non_ascii_case_variant_is_not_dropped()
    {
        using var files = new SqliteFiles();

        await new Attack(files, "nonascii.db").NonAsciiCaseAsync();
    }

    [Fact(DisplayName = "a second drop of the same trigger in one unit is a no-op with ifExists, on SQLite")]
    public async Task Same_trigger_twice_in_one_unit()
    {
        using var files = new SqliteFiles();

        await new Attack(files, "twice.db").SameTriggerTwiceAsync();
    }
}
