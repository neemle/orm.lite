using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.RowHistory;

public sealed class RowHistoryModeRuntimeTests
{
    private const string Prefix = RowHistoryDdl.VersionPrefix + "Tok_";

    private static readonly RowHistoryTable A = new("a_tab", "id", "deleted_at", "tenant_id", ["updated_at"]);

    private static readonly RowHistoryTable B = new("b_tab", "id", "deleted_at", "", []);

    private static RowHistoryTable In(RowHistoryTable t, RowHistoryMode mode) => t with { Mode = mode };

    private static EntityDescriptor Soft(string table, RowHistoryMode? mode = null, bool keyless = false)
    {
        var d = EntityDescriptor.Of("global::T." + table, table, true);
        if (!keyless) d = d.Property("Id", "id", ColumnType.Uuid, false, true);
        d = d.Property("Name", "name", ColumnType.Text, false, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", table);
        return mode is { } m ? d.History(m) : d;
    }

    private static async Task<string?> VersionsAsync(Scratch scratch) => await scratch.ScalarAsync(
        "SELECT group_concat(version) FROM schema_migrations WHERE version LIKE '" + RowHistoryDdl.VersionPrefix + "%'");

    private static async Task WriteAsync(Scratch scratch, string sql)
    {
        await using var connection = await scratch.Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> TriggersAsync(Scratch scratch, string table) => await scratch.ScalarAsync(
        "SELECT count(*) FROM sqlite_schema WHERE type = 'trigger' AND tbl_name = '" + table + "'");

    [Fact(DisplayName = "ORML-175 AC2 the set hash of Trigger, Orm and Off entries is the literal predicted, an Off entry is absent and an undefined mode is refused by name")]
    public void The_set_hash_reads_the_mode()
    {
        Assert.Equal("b560db24114b320b", RowHistoryDdl.SetHash([A]));
        Assert.Equal("79e6ff6300a705c6", RowHistoryDdl.SetHash([In(A, RowHistoryMode.Orm), In(B, RowHistoryMode.Off)]));
        Assert.Equal("da7f844b85132952", RowHistoryDdl.SetHash([A, In(B, RowHistoryMode.Orm)]));
        Assert.Equal("829c494c4f31c74f", RowHistoryDdl.SetHash([In(A, RowHistoryMode.Orm), B]));
        Assert.Equal("b560db24114b320b", RowHistoryDdl.SetHash([A, In(B, RowHistoryMode.Off)]));
        Assert.Equal("e3b0c44298fc1c14", RowHistoryDdl.SetHash([In(A, RowHistoryMode.Off), In(B, RowHistoryMode.Off)]));
        Assert.Equal("3e801f8802e1cc80", RowHistoryDdl.SetHash("app.actor", [In(A, RowHistoryMode.Off)]));
        Assert.NotEqual(RowHistoryDdl.SetHash([A]), RowHistoryDdl.SetHash([In(A, RowHistoryMode.Orm)]));
        Assert.Equal(
            "t",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => RowHistoryDdl.SetHash([new RowHistoryTable("t", "id", "deleted_at", "", []) { Mode = (RowHistoryMode)7 }]))
                .ParamName);
    }

    [Theory(DisplayName = "ORML-175 F2 a table of mode Off or Orm is refused by name by Install and by Reconcile on the SQLite provider, and a Trigger table installs its two triggers")]
    [InlineData(RowHistoryMode.Off)]
    [InlineData(RowHistoryMode.Orm)]
    public async Task Install_refuses_a_mode_other_than_trigger(RowHistoryMode mode)
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync("CREATE TABLE t (id TEXT PRIMARY KEY, deleted_at TEXT)");
        var table = new RowHistoryTable("t", "id", "deleted_at", "", []) { Mode = mode };

        var install = Assert.Throws<ArgumentException>(() => RowHistoryDdl.Install([table]));
        var reconcile = Assert.Throws<ArgumentException>(() => RowHistoryDdl.Reconcile(scratch.Db.Provider, [table]));

        Assert.Equal(
            "the row history mode " + mode + " is not available in this release; only Trigger is: t (Parameter 't')",
            install.Message);
        Assert.Equal(install.Message, reconcile.Message);
        Assert.Equal("0", await TriggersAsync(scratch, "t"));

        await MigrationRunner.ApplyAsync(
            scratch.Db.DataSource, scratch.Db.Provider, [RowHistoryDdl.Install([table with { Mode = RowHistoryMode.Trigger }])]);
        Assert.Equal("2", await TriggersAsync(scratch, "t"));
    }

    [Fact(DisplayName = "ORML-175 R4 the descriptor takes a mode, refuses one that is not a constant and one before the soft deletion, and the history table copies the mode")]
    public void The_descriptor_carries_the_mode()
    {
        Assert.Equal(RowHistoryMode.Trigger, Soft("a_tab").Soft!.Mode);
        Assert.Equal(RowHistoryMode.Off, Soft("a_tab", RowHistoryMode.Off).Soft!.Mode);
        Assert.Equal(RowHistoryMode.Orm, Soft("a_tab", RowHistoryMode.Orm).HistoryTable()!.Mode);
        Assert.Equal(RowHistoryMode.Trigger, Soft("a_tab").HistoryTable()!.Mode);
        Assert.Equal("mode", Assert.Throws<ArgumentOutOfRangeException>(() => Soft("a_tab").History((RowHistoryMode)7)).ParamName);
        Assert.Throws<InvalidOperationException>(
            () => EntityDescriptor.Of("global::T.P", "p", true).Property("Id", "id", ColumnType.Uuid, false, true)
                .History(RowHistoryMode.Trigger));
        Assert.Null(Soft("a_tab", RowHistoryMode.Orm, keyless: true).HistoryTable());
    }

    [Fact(DisplayName = "ORML-175 AC2 on real SQLite an Off entity beside a Trigger one is left out of the tracked set, gets no triggers and records no history")]
    public async Task An_off_entity_beside_a_trigger_one_is_not_tracked()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        var schema = OrmSchema.Of("Tok", Soft("c_tab", RowHistoryMode.Off), Soft("a_tab"));

        Assert.Equal(["a_tab"], schema.HistoryTables.Select(t => t.Table));
        await scratch.Db.MigrateAsync(schema.Contributions());

        Assert.Equal(Prefix + RowHistoryDdl.SetHash([new("a_tab", "id", "deleted_at", "", [])]), await VersionsAsync(scratch));
        Assert.Equal("2", await TriggersAsync(scratch, "a_tab"));
        Assert.Equal("0", await TriggersAsync(scratch, "c_tab"));
        await WriteAsync(scratch, "INSERT INTO a_tab (id, name) VALUES ('1', 'x'); INSERT INTO c_tab (id, name) VALUES ('1', 'x')");
        await WriteAsync(scratch, "UPDATE a_tab SET name = 'y'; UPDATE c_tab SET name = 'y'");
        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM row_history"));
        Assert.Equal("a_tab", await scratch.ScalarAsync("SELECT source_table FROM row_history"));
    }

    [Fact(DisplayName = "ORML-175 F3 on real SQLite a schema whose soft entities are all Off adds no history migration and no row_history table")]
    public async Task A_schema_of_off_entities_has_no_history_migration()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        var schema = OrmSchema.Of("Tok", Soft("a_tab", RowHistoryMode.Off), Soft("b_tab", RowHistoryMode.Off));

        Assert.Empty(schema.HistoryTables);
        Assert.Equal(3, schema.Contributions().Length);
        await scratch.Db.MigrateAsync(schema.Contributions());

        Assert.Equal("", await VersionsAsync(scratch));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_schema WHERE name = 'row_history'"));
        Assert.Equal("0", await TriggersAsync(scratch, "a_tab"));
    }

    [Fact(DisplayName = "ORML-175 F2 on real SQLite a schema with an Orm entity is refused by name when the history migration runs")]
    public async Task An_orm_entity_is_refused_when_the_migration_runs()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        var schema = OrmSchema.Of("Tok", Soft("a_tab", RowHistoryMode.Orm));

        Assert.Equal([RowHistoryMode.Orm], schema.HistoryTables.Select(t => t.Mode));
        var failure = await Assert.ThrowsAsync<ArgumentException>(() => scratch.Db.MigrateAsync(schema.Contributions()));

        Assert.Equal(
            "the row history mode Orm is not available in this release; only Trigger is: a_tab (Parameter 't')", failure.Message);
        Assert.Equal("0", await TriggersAsync(scratch, "a_tab"));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_schema WHERE name = 'row_history'"));
    }

    [Fact(DisplayName = "ORML-175 F3 on real SQLite the history migration follows the mode and not the table count: keyless Trigger and Orm keep it, keyless Off drops it, and Off beside keyless Trigger keeps it")]
    public async Task The_contribution_rule_reads_the_mode()
    {
        var empty = RowHistoryDdl.SetHash([]);
        foreach (var (mode, expected) in new (RowHistoryMode?, string)[]
        {
            (null, Prefix + empty), (RowHistoryMode.Trigger, Prefix + empty), (RowHistoryMode.Orm, Prefix + empty),
            (RowHistoryMode.Off, ""),
        })
        {
            await using var scratch = await Scratch.OpenAsync("sqlite");
            var schema = OrmSchema.Of("Tok", Soft("a_tab", mode, keyless: true));

            Assert.Empty(schema.HistoryTables);
            await scratch.Db.MigrateAsync(schema.Contributions());

            Assert.Equal(expected, await VersionsAsync(scratch));
            Assert.Equal("0", await TriggersAsync(scratch, "a_tab"));
        }
        await using var mixed = await Scratch.OpenAsync("sqlite");
        await mixed.Db.MigrateAsync(
            OrmSchema.Of("Tok", Soft("a_tab", RowHistoryMode.Off, keyless: true), Soft("b_tab", keyless: true)).Contributions());
        Assert.Equal(Prefix + empty, await VersionsAsync(mixed));
    }

    [Fact(DisplayName = "ORML-175 AC4 the four history read nodes require JsonDocument and nothing else")]
    public void The_read_nodes_require_json_document()
    {
        var state = new HistoryStateQuery(
            "t", "id", null, NodeList.Empty, NodeList.Empty, new Param(0, "t"), new Param(1, Guid.Empty), new Param(2, 1L), null);
        Node[] nodes =
        [
            new HistoryChangedKeys(new Param(0, "{}")),
            state,
            new HistoryRevertUpdate(state, "deleted_at", NodeList.Empty, null),
            new HistorySoftDeleteLookup(new Param(0, new[] { "t" }), new Param(1, new[] { Guid.Empty })),
        ];

        Assert.All(nodes, node => Assert.Equal([Capability.JsonDocument], node.Requires()));
    }

    [Fact(DisplayName = "ORML-175 R1 the SoftDelete attribute defaults its History to Trigger and carries the mode it is given")]
    public void The_attribute_carries_the_mode()
    {
        Assert.Equal(RowHistoryMode.Trigger, new SoftDeleteAttribute().History);
        Assert.Equal(RowHistoryMode.Off, new SoftDeleteAttribute { History = RowHistoryMode.Off }.History);
        Assert.Equal(RowHistoryMode.Orm, new SoftDeleteAttribute("DeletedAt") { History = RowHistoryMode.Orm }.History);
    }
}
