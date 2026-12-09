using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryTrackedSetTests
{
    private const string Empty = "e3b0c44298fc1c14";

    private static EntityDescriptor Soft(string table, RowHistoryMode? mode = null, bool keyless = false)
    {
        var d = EntityDescriptor.Of("global::T." + table, table, true);
        if (!keyless) d = d.Property("Id", "id", ColumnType.Uuid, false, true);
        d = d.Property("Name", "name", ColumnType.Text, false, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", table);
        return mode is { } m ? d.History(m) : d;
    }

    private static string[] HistoryVersions(OrmSchema schema) => schema.Contributions().Select(c => c.Version)
        .Where(v => v.StartsWith(RowHistoryDdl.VersionPrefix, StringComparison.Ordinal)).ToArray();

    [Fact(DisplayName = "ORML-175 AC2 the tracked set is the soft entities whose mode is not Off, in ordinal table order whatever the entity order")]
    public void The_tracked_set_leaves_out_off_entities_and_sorts_by_table()
    {
        var schema = OrmSchema.Of("Tok", Soft("d_tab", RowHistoryMode.Trigger), Soft("c_tab", RowHistoryMode.Off),
            Soft("b_tab", RowHistoryMode.Orm), Soft("a_tab"));

        Assert.Equal(["a_tab", "b_tab", "d_tab"], schema.HistoryTables.Select(t => t.Table));
        Assert.Equal(
            [RowHistoryMode.Trigger, RowHistoryMode.Orm, RowHistoryMode.Trigger], schema.HistoryTables.Select(t => t.Mode));
    }

    [Fact(DisplayName = "ORML-175 AC2 the history migration is named from the tracked set, whichever order the entities are declared in")]
    public void The_history_version_follows_the_sorted_tracked_set()
    {
        var forward = OrmSchema.Of("Tok", Soft("a_tab"), Soft("b_tab"));
        var reverse = OrmSchema.Of("Tok", Soft("b_tab"), Soft("a_tab"));

        Assert.Equal([RowHistoryDdl.VersionPrefix + "Tok_" + RowHistoryDdl.SetHash(forward.HistoryTables)], HistoryVersions(forward));
        Assert.Equal(HistoryVersions(forward), HistoryVersions(reverse));
        Assert.Equal(["a_tab", "b_tab"], reverse.HistoryTables.Select(t => t.Table));
    }

    [Fact(DisplayName = "ORML-175 AC2 a mode change of one entity changes the history migration name, and an unchanged TRIGGER set keeps it")]
    public void A_mode_change_renames_the_history_migration()
    {
        var trigger = HistoryVersions(OrmSchema.Of("Tok", Soft("a_tab"), Soft("b_tab")));
        var explicitTrigger = HistoryVersions(OrmSchema.Of("Tok", Soft("a_tab", RowHistoryMode.Trigger), Soft("b_tab", RowHistoryMode.Trigger)));
        var orm = HistoryVersions(OrmSchema.Of("Tok", Soft("a_tab"), Soft("b_tab", RowHistoryMode.Orm)));
        var off = HistoryVersions(OrmSchema.Of("Tok", Soft("a_tab"), Soft("b_tab", RowHistoryMode.Off)));

        Assert.Equal(trigger, explicitTrigger);
        Assert.Equal(["9900_orm_history_reconcile_Tok_" + RowHistoryDdl.SetHash([new("a_tab", "id", "deleted_at", "", [])])], off);
        Assert.Single(orm);
        Assert.Equal(3, new[] { trigger[0], orm[0], off[0] }.Distinct().Count());
    }

    [Fact(DisplayName = "ORML-175 AC2 a schema whose soft entities are all Off has no history contribution, and the three others are unchanged")]
    public void A_schema_of_off_entities_has_no_history_contribution()
    {
        var schema = OrmSchema.Of("Tok", Soft("a_tab", RowHistoryMode.Off), Soft("b_tab", RowHistoryMode.Off));

        Assert.True(schema.HasSoftDeletion);
        Assert.Empty(schema.HistoryTables);
        Assert.Empty(HistoryVersions(schema));
        Assert.Equal(3, schema.Contributions().Length);
    }

    [Fact(DisplayName = "ORML-175 F3 a hand-built keyless soft entity has no history table and the history contribution is still returned, as on origin/main 3fd2b901")]
    public void A_keyless_trigger_schema_keeps_its_contribution()
    {
        var schema = OrmSchema.Of("Tok", Soft("a_tab", keyless: true));

        Assert.True(schema.HasSoftDeletion);
        Assert.Empty(schema.HistoryTables);
        Assert.Equal([RowHistoryDdl.VersionPrefix + "Tok_" + Empty], HistoryVersions(schema));
        Assert.Equal(4, schema.Contributions().Length);
    }

    [Fact(DisplayName = "ORML-175 F3 a keyless soft entity of mode Orm keeps its contribution, and one of mode Off beside a Trigger one does not add a table")]
    public void The_contribution_rule_reads_the_mode_and_not_the_table_count()
    {
        Assert.Single(HistoryVersions(OrmSchema.Of("Tok", Soft("a_tab", RowHistoryMode.Orm, keyless: true))));
        Assert.Empty(HistoryVersions(OrmSchema.Of("Tok", Soft("a_tab", RowHistoryMode.Off, keyless: true))));
        Assert.Single(HistoryVersions(OrmSchema.Of("Tok", Soft("a_tab", RowHistoryMode.Off, keyless: true), Soft("b_tab", keyless: true))));
    }

    [Fact(DisplayName = "ORML-175 R4 the builder takes a mode, the descriptor carries it and the history table copies it")]
    public void The_builder_carries_the_mode()
    {
        Assert.Equal(RowHistoryMode.Trigger, Soft("a_tab").Soft!.Mode);
        Assert.Equal(RowHistoryMode.Off, Soft("a_tab", RowHistoryMode.Off).Soft!.Mode);
        Assert.Equal(RowHistoryMode.Orm, Soft("a_tab", RowHistoryMode.Orm).HistoryTable()!.Mode);
        Assert.Equal(RowHistoryMode.Trigger, Soft("a_tab").HistoryTable()!.Mode);
    }

    [Fact(DisplayName = "ORML-175 R4 a tenant-scoped soft entity carries its mode into the history table beside its tenant column")]
    public void A_tenant_scoped_entity_carries_its_mode()
    {
        var table = Soft("a_tab", RowHistoryMode.Orm).Tenant("tenant_id").HistoryTable()!;

        Assert.Equal(("tenant_id", RowHistoryMode.Orm), (table.TenantColumn, table.Mode));
    }

    [Fact(DisplayName = "ORML-175 R4 the builder refuses a value that is not a RowHistoryMode constant and a mode before the soft deletion is declared")]
    public void The_builder_refuses_what_it_cannot_carry()
    {
        var plain = EntityDescriptor.Of("global::T.P", "p", true).Property("Id", "id", ColumnType.Uuid, false, true);

        Assert.Equal("mode", Assert.Throws<ArgumentOutOfRangeException>(() => Soft("a_tab").History((RowHistoryMode)7)).ParamName);
        Assert.Throws<InvalidOperationException>(() => plain.History(RowHistoryMode.Trigger));
    }

    [Theory(DisplayName = "ORML-175 F2 a table of mode Off or Orm is refused by name by every entry point that would attach triggers, so P1 attaches triggers for Trigger only")]
    [InlineData(RowHistoryMode.Off)]
    [InlineData(RowHistoryMode.Orm)]
    public void The_install_entry_points_refuse_a_mode_other_than_trigger(RowHistoryMode mode)
    {
        var table = new RowHistoryTable("t", "id", "deleted_at", "", []) { Mode = mode };

        foreach (var attempt in new Action[]
        {
            () => RowHistoryDdl.Install([table]),
            () => RowHistoryDdl.Reconcile(PostgresProvider.Instance, [table]),
            () => RowHistoryDdl.Reconcile(new SqliteProvider(TimeSpan.FromSeconds(1)), [table]),
        })
            Assert.Contains(mode.ToString(), Assert.Throws<ArgumentException>(attempt).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-175 F2 the install of a Trigger table still renders on PostgreSQL and is still the RowHistoryInstall node")]
    public void A_trigger_table_still_installs()
    {
        var table = new RowHistoryTable("t", "id", "deleted_at", "", []);

        Assert.NotEmpty(RowHistoryDdl.Reconcile(PostgresProvider.Instance, [table]));
        Assert.IsType<RowHistoryInstall>(RowHistoryDdl.Install([table]));
    }
}
