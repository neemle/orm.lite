using System.Reflection;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.Model;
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

    private static EntityDescriptor Tenanted(string table, RowHistoryMode? mode = null) =>
        Soft(table, mode)
            .Property("TenantId", "tenant_id", ColumnType.Uuid, false, false)
            .Property("UpdatedAt", "updated_at", ColumnType.Timestamp, true, false)
            .Tenant("tenant_id")
            .Unversioned("updated_at");

    [Fact(DisplayName = "ORML-175 AC2 on real SQLite the history migration is named by the set hash of the Trigger entries only, so an Off entry is absent from the name and an Orm entry is refused by name before any trigger exists")]
    public async Task The_set_hash_reads_the_mode()
    {
        foreach (var (entities, hash) in new (Func<EntityDescriptor[]>, string)[]
        {
            (() => [Tenanted("a_tab")], "b560db24114b320b"),
            (() => [Tenanted("a_tab"), Soft("b_tab", RowHistoryMode.Off)], "b560db24114b320b"),
            (() => [Tenanted("a_tab"), Soft("b_tab")], "228e5aa461cc3f52"),
            (() => [Soft("a_tab", keyless: true)], "e3b0c44298fc1c14"),
        })
        {
            await using var scratch = await Scratch.OpenAsync("sqlite");
            var schema = OrmSchema.Of("Tok", entities());

            await scratch.Db.MigrateAsync(schema.Contributions());

            Assert.Equal(Prefix + hash, await VersionsAsync(scratch));
            Assert.Equal(schema.HistoryTables.Count > 0 ? "2" : "0", await TriggersAsync(scratch, "a_tab"));
        }

        foreach (var (entities, hash, refused) in new (Func<EntityDescriptor[]>, string, string)[]
        {
            (() => [Tenanted("a_tab", RowHistoryMode.Orm), Soft("b_tab", RowHistoryMode.Off)], "79e6ff6300a705c6", "a_tab"),
            (() => [Tenanted("a_tab"), Soft("b_tab", RowHistoryMode.Orm)], "da7f844b85132952", "b_tab"),
            (() => [Tenanted("a_tab", RowHistoryMode.Orm), Soft("b_tab")], "829c494c4f31c74f", "a_tab"),
        })
        {
            await using var scratch = await Scratch.OpenAsync("sqlite");
            var contributions = OrmSchema.Of("Tok", entities()).Contributions();

            Assert.Equal(Prefix + hash, Assert.Single(contributions, c => c.Version.StartsWith(RowHistoryDdl.VersionPrefix)).Version);
            var failure = await Assert.ThrowsAsync<ArgumentException>(() => scratch.Db.MigrateAsync(contributions));

            Assert.Equal(
                "the row history mode Orm is not available in this release; only Trigger is: " + refused + " (Parameter 't')",
                failure.Message);
            Assert.Equal("", await VersionsAsync(scratch));
            Assert.Equal("0", await TriggersAsync(scratch, "a_tab"));
            Assert.Equal("0", await TriggersAsync(scratch, "b_tab"));
        }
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

    [Fact(DisplayName = "ORML-175 R4 on real SQLite the descriptor mode decides the triggers and the recorded history of its table, an Orm table is refused by name, and the builder refuses a mode that is no constant and one before the soft deletion")]
    public async Task The_descriptor_carries_the_mode()
    {
        foreach (var (mode, expected, triggers, history) in new (RowHistoryMode?, RowHistoryMode, string, string?)[]
        {
            (null, RowHistoryMode.Trigger, "2", "1"),
            (RowHistoryMode.Trigger, RowHistoryMode.Trigger, "2", "1"),
            (RowHistoryMode.Off, RowHistoryMode.Off, "0", null),
            (RowHistoryMode.Orm, RowHistoryMode.Orm, "0", null),
        })
        {
            await using var scratch = await Scratch.OpenAsync("sqlite");
            var descriptor = Soft("a_tab", mode);

            Assert.Equal(expected, descriptor.Soft!.Mode);
            Assert.Equal(expected, descriptor.HistoryTable()!.Mode);
            var schema = OrmSchema.Of("Tok", descriptor);
            if (expected == RowHistoryMode.Orm)
            {
                var failure = await Assert.ThrowsAsync<ArgumentException>(() => scratch.Db.MigrateAsync(schema.Contributions()));
                Assert.Equal(
                    "the row history mode Orm is not available in this release; only Trigger is: a_tab (Parameter 't')", failure.Message);
            }
            else
            {
                await scratch.Db.MigrateAsync(schema.Contributions());
                await WriteAsync(scratch, "INSERT INTO a_tab (id, name) VALUES ('1', 'x'); UPDATE a_tab SET name = 'y'");
            }

            Assert.Equal(triggers, await TriggersAsync(scratch, "a_tab"));
            Assert.Equal(
                history,
                await scratch.ScalarAsync("SELECT count(*) FROM sqlite_schema WHERE name = 'row_history'") == "0"
                    ? null
                    : await scratch.ScalarAsync("SELECT count(*) FROM row_history"));
        }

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

    [Fact(DisplayName = "ORML-175 AC4 on real SQLite the four history reads run through their nodes, and the four nodes require JsonDocument and nothing else")]
    public async Task The_read_nodes_require_json_document()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.Db.MigrateAsync();
        var db = scratch.Db;
        var doc = new SoftDoc { Id = Guid.NewGuid(), Title = "first" };
        await SoftDocOrm.InsertAsync(db, doc);
        doc.Title = "second";
        await SoftDocOrm.UpdateAsync(db, doc);
        var entry = Assert.Single(OrmMeta.SoftTypedEntries(), e => e.ClrType == typeof(SoftDoc));
        var first = Assert.Single(await RowHistoryRead.VersionsAsync(db, "it_soft_docs", doc.Id));
        using var state = await RowHistoryRead.StateOfVersionAsync(db, "it_soft_docs", doc.Id, first.Id);
        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            Assert.Equal(1, await RowHistoryRevert.RevertAsync(unit, entry, doc.Id, first.Id, Guid.Empty, includeStatus: false));
            await unit.CommitAsync();
        }
        var restored = await scratch.ScalarAsync("SELECT title || '/' || version FROM it_soft_docs");
        var live = (await SoftDocOrm.GetAsync(db, doc.Id))!;
        Assert.Equal(1, await SoftDocOrm.DeleteAsync(db, doc.Id, live.Version));
        var trash = Assert.Single(
            (await SoftTrashRead.ListAsync(db, [entry], Guid.Empty, new SoftTrashFilter(IncludePlatform: true), 0, 10)).Rows,
            r => r.Id == doc.Id);
        var versions = await RowHistoryRead.VersionsAsync(db, "it_soft_docs", doc.Id);

        Assert.Equal(
            ["soft_delete:deleted_at+version", "update:title+version", "update:title+version"],
            versions.Select(v => v.Op + ":" + string.Join("+", v.ChangedKeys)));
        Assert.Equal("first", state!.RootElement.GetProperty("title").GetString());
        Assert.Equal(1, state.RootElement.GetProperty("version").GetInt64());
        Assert.Equal("first/1", restored);
        Assert.Equal(("soft_doc", "unknown"), (trash.EntityToken, trash.ActorKind));

        var lookup = new HistoryStateQuery(
            "t", "id", null, NodeList.Empty, NodeList.Empty, new Param(0, "t"), new Param(1, Guid.Empty), new Param(2, 1L), null);
        Node[] nodes =
        [
            new HistoryChangedKeys(new Param(0, "{}")),
            lookup,
            new HistoryRevertUpdate(lookup, "deleted_at", NodeList.Empty, null),
            new HistorySoftDeleteLookup(new Param(0, new[] { "t" }), new Param(1, new[] { Guid.Empty })),
        ];

        Assert.All(nodes, node => Assert.Equal([Capability.JsonDocument], node.Requires()));
    }

    [Fact(DisplayName = "ORML-175 R1 on real SQLite the SoftDelete attribute of a generated entity carries History Trigger by default, and that entity gets its two triggers and records its updates")]
    public async Task The_attribute_carries_the_mode()
    {
        Assert.Equal(RowHistoryMode.Trigger, typeof(SoftDoc).GetCustomAttribute<SoftDeleteAttribute>()!.History);
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.Db.MigrateAsync();
        var doc = new SoftDoc { Id = Guid.NewGuid(), Title = "first" };
        await SoftDocOrm.InsertAsync(scratch.Db, doc);
        doc.Title = "second";
        await SoftDocOrm.UpdateAsync(scratch.Db, doc);

        Assert.Equal("2", await TriggersAsync(scratch, "it_soft_docs"));
        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM row_history WHERE source_table = 'it_soft_docs'"));
    }

    [Fact(DisplayName = "ORML-175 AC2 on real SQLite the set hash refuses a mode that is no constant by the parameter t, and the same table in Trigger mode names the history migration that runs")]
    public async Task The_set_hash_refuses_a_mode_that_is_no_constant()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");

        var failure = Assert.Throws<ArgumentOutOfRangeException>(() => RowHistoryDdl.SetHash([In(A, (RowHistoryMode)7)]));
        await scratch.Db.MigrateAsync(OrmSchema.Of("Tok", Tenanted("a_tab")).Contributions());

        Assert.Equal("t", failure.ParamName);
        Assert.Equal((RowHistoryMode)7, failure.ActualValue);
        Assert.StartsWith("not a row history mode", failure.Message);
        Assert.Equal("b560db24114b320b", RowHistoryDdl.SetHash([A]));
        Assert.Equal(Prefix + RowHistoryDdl.SetHash([A]), await VersionsAsync(scratch));
    }
}
