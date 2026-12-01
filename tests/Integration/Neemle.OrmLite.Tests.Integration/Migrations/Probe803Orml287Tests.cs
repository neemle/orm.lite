using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// LANE PROBES of the cross-agent attack review of the rename/sequence item (executed on CI, not admitted tests).
// Each probe asserts the behaviour a user would expect; a red probe is an observed defect.
public sealed class Probe803Orml287Tests
{
    private static Task ApplyAsync(Scratch scratch, params Node[] operations) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, operations);

    private static Node Table(string name, params string[] extra) =>
        new CreateTable(name, NodeList.Of(
            new Node[] { new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true) }
                .Concat(extra.Select(e => (Node)new ColumnDef(e, new TypeRef(ColumnType.Timestamp)))).ToList()));

    private static async Task ExecuteAsync(Scratch scratch, string sql)
    {
        await using var connection = await scratch.Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(Scratch scratch, string sql) => long.Parse((await scratch.ScalarAsync(sql))!);

    private static Task<long> HasColumnAsync(Scratch scratch, string table, string column) =>
        CountAsync(scratch, "SELECT count(*) FROM pragma_table_info('" + table + "') WHERE name = '" + column + "'");

    [SkippableFact(DisplayName = "P1 sqlite: after a rename, removing the soft-delete column under the new name removes it")]
    public async Task P1_soft_delete_removal_after_rename()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await ApplyAsync(scratch, Table("t"), new SoftDeleteColumn("t", "v1", false), new RenameTable("t", "u"));
        Assert.Equal(1, await HasColumnAsync(scratch, "u", "deleted_at"));
        await ApplyAsync(scratch, new SoftDeleteColumn("u", "v1", true));
        Assert.Equal(0, await HasColumnAsync(scratch, "u", "deleted_at"));
    }

    [SkippableFact(DisplayName = "P2 sqlite: a table created later under the renamed table's old name does not inherit its soft-delete marker")]
    public async Task P2_stale_marker_reused_by_a_new_table()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await ApplyAsync(scratch, Table("t"), new SoftDeleteColumn("t", "v1", false), new RenameTable("t", "u"));
        await ApplyAsync(scratch, Table("t", "deleted_at"));
        await ApplyAsync(scratch, new SoftDeleteColumn("t", "v1", true));
        Assert.Equal(1, await HasColumnAsync(scratch, "t", "deleted_at"));
    }

    [SkippableTheory(DisplayName = "P3 a Script that installs history and then renames the table is refused")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task P3_script_installs_history_then_renames(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await ApplyAsync(scratch, Table("t", "deleted_at"));
        var install = RowHistoryDdl.Install([new RowHistoryTable("t", "id", "deleted_at", "", [])]);
        var refusal = await Record.ExceptionAsync(() => ApplyAsync(scratch, new Script(NodeList.Of([install, new RenameTable("t", "u")]))));
        Assert.NotNull(refusal);
        Assert.Equal(1, await CountAsync(scratch, provider == "sqlite"
            ? "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 't'"
            : "SELECT count(*) FROM pg_class WHERE relkind = 'r' AND relname = 't'"));
    }

    [SkippableFact(DisplayName = "P4 postgres: a user trigger that happens to be named row_history_u on a table without history does not block a rename")]
    public async Task P4_foreign_trigger_named_like_ours()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await ApplyAsync(scratch, Table("t"));
        await ExecuteAsync(scratch, "CREATE FUNCTION f_noop() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END $$");
        await ExecuteAsync(scratch, "CREATE TRIGGER row_history_u BEFORE UPDATE ON t FOR EACH ROW EXECUTE FUNCTION f_noop()");
        await ApplyAsync(scratch, new RenameTable("t", "u"));
        Assert.Equal(1, await CountAsync(scratch, "SELECT count(*) FROM pg_class WHERE relkind = 'r' AND relname = 'u'"));
    }

    [SkippableFact(DisplayName = "P5 postgres: CreateSequence over a name that a table holds is not silently skipped")]
    public async Task P5_if_not_exists_over_a_table_name()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await ApplyAsync(scratch, Table("tbl"));
        var outcome = await Record.ExceptionAsync(() => ApplyAsync(scratch, new CreateSequence("tbl")));
        var sequences = await CountAsync(scratch, "SELECT count(*) FROM pg_class WHERE relkind = 'S' AND relname = 'tbl'");
        Assert.True(outcome is not null || sequences == 1, "no error and no sequence: the create was skipped silently");
    }

    [SkippableFact(DisplayName = "P5b postgres: the derived Down of a CreateSequence that skipped a table of that name leaves the table alone or fails clearly")]
    public async Task P5b_down_of_a_skipped_create()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await ApplyAsync(scratch, Table("tbl2"));
        var version = MigrationContribution.Of("0200_seq", Reversibility.Reversible, [new CreateSequence("tbl2")]);
        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [version]);
        var down = await Record.ExceptionAsync(() => MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, version));
        Assert.Equal(1, await CountAsync(scratch, "SELECT count(*) FROM pg_class WHERE relkind = 'r' AND relname = 'tbl2'"));
        Assert.True(down is null || down.Message.Length > 0, down?.Message);
    }

    [SkippableFact(DisplayName = "P6 postgres: the Down of a CreateSequence that skipped an existing sequence drops that sequence")]
    public async Task P6_down_drops_a_preexisting_sequence()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await ExecuteAsync(scratch, "CREATE SEQUENCE keep_me START WITH 500");
        var version = MigrationContribution.Of("0201_seq", Reversibility.Reversible, [new CreateSequence("keep_me")]);
        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [version]);
        await MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, version);
        Assert.Equal(1, await CountAsync(scratch, "SELECT count(*) FROM pg_class WHERE relkind = 'S' AND relname = 'keep_me'"));
    }

    [SkippableFact(DisplayName = "P7 postgres: a source name longer than 63 bytes does not rename the table its 63-byte prefix names")]
    public async Task P7_truncated_source_name()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        var prefix = new string('a', 63);
        await ApplyAsync(scratch, Table(prefix));
        var outcome = await Record.ExceptionAsync(() => ApplyAsync(scratch, new RenameTable(prefix + "_different", "moved")));
        Assert.True(outcome is not null, "the 63-byte table was renamed through a 70-byte name");
    }

    [SkippableFact(DisplayName = "P8 postgres: RenameTable names a view or a materialized view and renames it")]
    public async Task P8_rename_of_a_view()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await ApplyAsync(scratch, Table("t"));
        await ExecuteAsync(scratch, "CREATE VIEW v AS SELECT id FROM t");
        await ExecuteAsync(scratch, "CREATE MATERIALIZED VIEW mv AS SELECT id FROM t");
        await ApplyAsync(scratch, new RenameTable("v", "v2"), new RenameTable("mv", "mv2"));
        Assert.Equal(2, await CountAsync(scratch, "SELECT count(*) FROM pg_class WHERE relname IN ('v2', 'mv2')"));
    }

    [SkippableFact(DisplayName = "P9 sqlite: RenameTable of a view is refused by the engine and the unit rolls back")]
    public async Task P9_rename_of_a_view_sqlite()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await ApplyAsync(scratch, Table("t"));
        await ExecuteAsync(scratch, "CREATE VIEW v AS SELECT id FROM t");
        var outcome = await Record.ExceptionAsync(() => ApplyAsync(scratch, new RenameTable("v", "v2")));
        Assert.NotNull(outcome);
        Assert.Equal(1, await CountAsync(scratch, "SELECT count(*) FROM sqlite_master WHERE type = 'view' AND name = 'v'"));
    }

    [SkippableTheory(DisplayName = "P10 sequence extremes: increment long.MinValue from -1, and long.MaxValue from 1 are accepted or refused by the engine, not by a parse failure in the library text")]
    [InlineData(-1L, long.MinValue)]
    [InlineData(1L, long.MaxValue)]
    [InlineData(long.MinValue, -1L)]
    [InlineData(long.MaxValue, -1L)]
    public async Task P10_extremes(long start, long increment)
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        var outcome = await Record.ExceptionAsync(() => ApplyAsync(scratch, new CreateSequence("s_ext", start, increment)));
        var seen = outcome?.GetBaseException().Message ?? "created";
        Assert.True(outcome is null, start + "/" + increment + ": " + seen);
    }

    [SkippableFact(DisplayName = "P11 sqlite: a Script holding a sequence node is refused before its siblings run")]
    public async Task P11_script_child_sequence()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        var refusal = await Record.ExceptionAsync(() => ApplyAsync(scratch, Table("x"), new Script(NodeList.Of([Table("y"), new CreateSequence("s")]))));
        Assert.IsType<CapabilityNotSupportedException>(refusal);
        Assert.Equal(0, await CountAsync(scratch, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name IN ('x', 'y')"));
    }

    [SkippableFact(DisplayName = "P12 postgres: DropSequence of a sequence a column default depends on is refused and nothing changes")]
    public async Task P12_drop_of_a_used_sequence()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await ApplyAsync(scratch, new CreateSequence("s_used"), Table("t"));
        await ExecuteAsync(scratch, "ALTER TABLE t ADD COLUMN n bigint DEFAULT nextval('s_used')");
        var outcome = await Record.ExceptionAsync(() => ApplyAsync(scratch, new DropSequence("s_used")));
        Assert.NotNull(outcome);
        Assert.Equal(1, await CountAsync(scratch, "SELECT count(*) FROM pg_class WHERE relkind = 'S' AND relname = 's_used'"));
    }

    [SkippableTheory(DisplayName = "P13 rename to a name that differs only by case, and back")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task P13_case_only_rename(string provider)
    {
        await using var scratch = await Scratch.OpenAsync(provider);
        await ApplyAsync(scratch, Table("tcase"));
        var outcome = await Record.ExceptionAsync(() => ApplyAsync(scratch, new RenameTable("tcase", "TCASE")));
        Assert.True(outcome is null, outcome?.GetBaseException().Message);
    }

    [SkippableFact(DisplayName = "P14 postgres: a DropSequence name longer than 63 bytes does not drop the sequence its 63-byte prefix names")]
    public async Task P14_truncated_drop_name()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        var prefix = new string('a', 63);
        await ApplyAsync(scratch, new CreateSequence(prefix));
        var outcome = await Record.ExceptionAsync(() => ApplyAsync(scratch, new DropSequence(prefix + "x")));
        Assert.True(outcome is not null, "the 63-byte sequence was dropped through a 64-byte name");
    }

    [SkippableFact(DisplayName = "P15 sqlite: a table whose user trigger merely starts with the history prefix is not renamed by the typed rename (prefix path, no marker)")]
    public async Task P15_prefix_path_user_trigger()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await ApplyAsync(scratch, Table("t"));
        await ExecuteAsync(scratch, "CREATE TRIGGER orm_history_mine AFTER UPDATE ON t BEGIN SELECT 1; END");
        var outcome = await Record.ExceptionAsync(() => ApplyAsync(scratch, new RenameTable("t", "u")));
        Assert.True(outcome is null, outcome?.Message);
    }
}
