using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// QA probe for ORML-287 (not part of the item): adversarial cases the item's own tests do not run.
public sealed class QaProbe287Tests
{
    private static readonly Guid Ann = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private static NodeList Columns(params string[] names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    private static Node Table(string name) => new CreateTable(name, NodeList.Of(
    [
        new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true),
        new ColumnDef("name", new TypeRef(ColumnType.Text)),
        new ColumnDef("deleted_at", new TypeRef(ColumnType.Timestamp)),
    ]));

    private static Node Install(string table) => RowHistoryDdl.Install([new RowHistoryTable(table, "id", "deleted_at", "", [])]);

    private static async Task<bool> ExistsAsync(Scratch s, string table) => await s.ScalarAsync(s.Provider == "sqlite"
        ? "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '" + table.Replace("'", "''") + "'"
        : "SELECT count(*) FROM pg_class WHERE relkind = 'r' AND relname = '" + table.Replace("'", "''") + "'") == "1";

    [SkippableTheory(DisplayName = "QA: history installed earlier in the SAME unit is seen by the rename guard")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Same_unit_install_then_rename_is_refused(string provider)
    {
        await using var s = await Scratch.OpenAsync(provider);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [Table("t"), Install("t"), new RenameTable("t", "u")]));

        Assert.Contains("history", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(await ExistsAsync(s, "u"));
        Assert.False(await ExistsAsync(s, "t"));
    }

    [SkippableTheory(DisplayName = "QA: the derived Down of a rename is refused once the renamed table carries history")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Down_is_refused_after_history_appears(string provider)
    {
        await using var s = await Scratch.OpenAsync(provider);
        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [Table("a")]);
        var v = MigrationContribution.Of("0100_ren", Reversibility.Reversible, [new RenameTable("a", "b")]);
        await MigrationRunner.RunAsync(s.Db.DataSource, s.Db.Provider, [v]);
        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [Install("b")]);

        await Assert.ThrowsAnyAsync<Exception>(() => MigrationRunner.RevertAsync(s.Db.DataSource, s.Db.Provider, v));

        Assert.True(await ExistsAsync(s, "b"));
        Assert.False(await ExistsAsync(s, "a"));
        Assert.Equal("1", await s.ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '0100_ren'"));
    }

    [SkippableTheory(DisplayName = "QA: three renames in one unit swap two tables")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_swap_in_one_unit(string provider)
    {
        await using var s = await Scratch.OpenAsync(provider);
        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [Table("a"), Table("b")]);
        await s.ExecuteAsync($"INSERT INTO a (id, name) VALUES ('{Ann}', 'from_a')");
        await s.ExecuteAsync($"INSERT INTO b (id, name) VALUES ('{Ann}', 'from_b')");

        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider,
            [new RenameTable("a", "tmp"), new RenameTable("b", "a"), new RenameTable("tmp", "b")]);

        Assert.Equal("from_b", await s.ScalarAsync("SELECT name FROM a"));
        Assert.Equal("from_a", await s.ScalarAsync("SELECT name FROM b"));
        Assert.False(await ExistsAsync(s, "tmp"));
    }

    [SkippableTheory(DisplayName = "QA: a unit that rebuilds a table (foreign keys off on SQLite) then renames its parent leaves the key on the new name and enforced")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Fk_follows_a_rename_after_a_rebuild(string provider)
    {
        await using var s = await Scratch.OpenAsync(provider);
        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider,
        [
            Table("parent"),
            new CreateTable("child",
                NodeList.Of([new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true), new ColumnDef("parent_id", new TypeRef(ColumnType.Uuid), false)]),
                NodeList.Of([new ForeignKeyDef("fk_child_parent", Columns("parent_id"), "parent", Columns("id"))])),
        ]);
        await s.ExecuteAsync($"INSERT INTO parent (id, name) VALUES ('{Ann}', 'ann')");
        await s.ExecuteAsync($"INSERT INTO child (id, parent_id) VALUES ('{Guid.NewGuid()}', '{Ann}')");
        var nodes = new MigrationBuilder(s.Db.Provider)
            .DropForeignKey("fk_child_parent", "child")
            .AddForeignKey("fk_child_parent2", "child", "parent_id", "parent", "id")
            .RenameTable("parent", "people").Nodes;

        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, nodes);

        Assert.Equal("people", await s.ScalarAsync(provider == "sqlite"
            ? "SELECT \"table\" FROM pragma_foreign_key_list('child')"
            : "SELECT confrelid::regclass::text FROM pg_constraint WHERE conname = 'fk_child_parent2'"));
        if (provider == "sqlite") Assert.Equal("0", await s.ScalarAsync("SELECT count(*) FROM pragma_foreign_key_check"));
        await using var conn = await s.Db.DataSource.OpenConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"INSERT INTO child (id, parent_id) VALUES ('{Guid.NewGuid()}', '{Guid.NewGuid()}')";
        await Assert.ThrowsAnyAsync<DbException>(() => cmd.ExecuteNonQueryAsync());
    }

    [SkippableTheory(DisplayName = "QA: odd table names (quotes, spaces, percent, a keyword) rename on both engines")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Odd_names(string provider)
    {
        await using var s = await Scratch.OpenAsync(provider);
        const string from = "Order \"Items\" 100%";
        const string to = "select";
        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [Table(from)]);
        await s.ExecuteAsync($"INSERT INTO \"Order \"\"Items\"\" 100%\" (id, name) VALUES ('{Ann}', 'x')");

        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [new RenameTable(from, to)]);

        Assert.True(await ExistsAsync(s, to));
        Assert.False(await ExistsAsync(s, from));
        Assert.Equal("x", await s.ScalarAsync("SELECT name FROM \"select\""));
    }

    [SkippableFact(DisplayName = "QA: PostgreSQL keeps the old names of the primary key and the index, as the docs say")]
    public async Task Postgres_old_names_stay()
    {
        await using var s = await Scratch.OpenAsync("postgres");
        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [Table("parent"), new CreateIndex("ix_parent_name", "parent", Columns("name"))]);

        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [new RenameTable("parent", "people")]);

        Assert.Equal("parent_pkey", await s.ScalarAsync("SELECT conname FROM pg_constraint WHERE conrelid = 'people'::regclass AND contype = 'p'"));
        Assert.Equal("people", await s.ScalarAsync("SELECT tablename FROM pg_indexes WHERE indexname = 'ix_parent_name'"));
    }

    [SkippableFact(DisplayName = "QA: PostgreSQL sequence with quotes and spaces in its name; boundaries of the identifier limit")]
    public async Task Sequence_odd_name_and_limit()
    {
        await using var s = await Scratch.OpenAsync("postgres");
        var name = "Seq \"Q\" 1";
        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [new CreateSequence(name, 5, 5)]);
        Assert.Equal("5", await s.ScalarAsync("SELECT nextval('\"Seq \"\"Q\"\" 1\"')"));
        var sixtyThree = new string('s', 63);
        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [new CreateSequence(sixtyThree)]);
        Assert.Equal("1", await s.ScalarAsync($"SELECT nextval('\"{sixtyThree}\"')"));
        await Assert.ThrowsAsync<IdentifierTooLongException>(() =>
            MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [new CreateSequence(new string('s', 64))]));
        await MigrationRunner.ApplyAsync(s.Db.DataSource, s.Db.Provider, [new DropSequence(name), new DropSequence(sixtyThree)]);
        Assert.Equal("0", await s.ScalarAsync("SELECT count(*) FROM pg_class WHERE relkind = 'S'"));
    }
}
