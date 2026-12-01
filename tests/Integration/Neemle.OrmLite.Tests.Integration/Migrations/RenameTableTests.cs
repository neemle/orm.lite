using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-287 (AC1, AC4): RenameTable on both engines. The rename keeps the rows, the index, the foreign key that points at
// the table (and that the engine still enforces) and a view over it; the derived Down renames back; an engine error
// (a missing source, an existing target, the same name) rolls the unit back with its version.
public sealed class RenameTableTests
{
    private static readonly Guid Ann = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private static readonly Guid Bob = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    private static readonly MigrationContribution Rename =
        MigrationContribution.Of("0100_rename", Reversibility.Reversible, [new RenameTable("parent", "people")]);

    private static NodeList Columns(params string[] names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    private static Node[] Schema() =>
    [
        new CreateTable("parent", NodeList.Of(
            [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true), new ColumnDef("name", new TypeRef(ColumnType.Text))])),
        new CreateIndex("ix_parent_name", "parent", Columns("name")),
        new CreateTable(
            "child",
            NodeList.Of([new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true), new ColumnDef("parent_id", new TypeRef(ColumnType.Uuid), false)]),
            NodeList.Of([new ForeignKeyDef("fk_child_parent", Columns("parent_id"), "parent", Columns("id"))])),
    ];

    private static async Task ExecuteAsync(Scratch scratch, string sql)
    {
        await using var connection = await scratch.Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ReadAsync(Scratch scratch, string sql)
    {
        await using var connection = await scratch.Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private static async Task<Scratch> SeededAsync(string provider)
    {
        var scratch = await Scratch.OpenAsync(provider);
        await MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, Schema());
        await ExecuteAsync(scratch, $"INSERT INTO parent (id, name) VALUES ('{Ann}', 'ann'), ('{Bob}', 'bob')");
        await ExecuteAsync(scratch, $"INSERT INTO child (id, parent_id) VALUES ('{Guid.NewGuid()}', '{Ann}')");
        await ExecuteAsync(scratch, "CREATE VIEW parent_names AS SELECT id, name FROM parent");
        return scratch;
    }

    private static Task<string?> TableOfIndexAsync(Scratch scratch) => ReadAsync(scratch, scratch.Provider == "sqlite"
        ? "SELECT tbl_name FROM sqlite_master WHERE type = 'index' AND name = 'ix_parent_name'"
        : "SELECT tablename FROM pg_indexes WHERE indexname = 'ix_parent_name'");

    private static Task<string?> TargetOfForeignKeyAsync(Scratch scratch) => ReadAsync(scratch, scratch.Provider == "sqlite"
        ? "SELECT \"table\" FROM pragma_foreign_key_list('child')"
        : "SELECT confrelid::regclass::text FROM pg_constraint WHERE conname = 'fk_child_parent'");

    private static async Task<bool> ExistsAsync(Scratch scratch, string table) => await ReadAsync(scratch, scratch.Provider == "sqlite"
        ? "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '" + table + "'"
        : "SELECT count(*) FROM pg_class WHERE relkind = 'r' AND relname = '" + table + "'") == "1";

    private static async Task AssertEnforcedAsync(Scratch scratch, string parent)
    {
        await Assert.ThrowsAnyAsync<DbException>(() =>
            ExecuteAsync(scratch, $"INSERT INTO child (id, parent_id) VALUES ('{Guid.NewGuid()}', '{Guid.NewGuid()}')"));
        await ExecuteAsync(scratch, $"INSERT INTO child (id, parent_id) VALUES ('{Guid.NewGuid()}', '{Bob}')");
        Assert.Equal("2", await ReadAsync(scratch, "SELECT count(*) FROM child"));
        await ExecuteAsync(scratch, "DELETE FROM child WHERE parent_id = '" + Bob + "'");
        Assert.Equal("2", await ReadAsync(scratch, "SELECT count(*) FROM " + parent));
    }

    [SkippableTheory(DisplayName = "a rename keeps the rows, the index, the foreign key and its enforcement and a view over the table; its Down renames back")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_rename_keeps_everything(string provider)
    {
        await using var scratch = await SeededAsync(provider);
        if (provider == "sqlite") Assert.Equal("1", await ReadAsync(scratch, "PRAGMA foreign_keys"));
        await Assert.ThrowsAnyAsync<DbException>(() =>
            ExecuteAsync(scratch, $"INSERT INTO child (id, parent_id) VALUES ('{Guid.NewGuid()}', '{Guid.NewGuid()}')"));

        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [Rename]);

        Assert.False(await ExistsAsync(scratch, "parent"));
        Assert.True(await ExistsAsync(scratch, "people"));
        Assert.Equal("ann|bob", await ReadAsync(scratch, scratch.Provider == "sqlite"
            ? "SELECT group_concat(name, '|') FROM (SELECT name FROM people ORDER BY name)"
            : "SELECT string_agg(name, '|' ORDER BY name) FROM people"));
        Assert.Equal("people", await TableOfIndexAsync(scratch));
        Assert.Equal("people", await TargetOfForeignKeyAsync(scratch));
        Assert.Equal("2", await ReadAsync(scratch, "SELECT count(*) FROM parent_names"));
        if (provider == "sqlite")
            Assert.Contains("people", (await ReadAsync(scratch, "SELECT sql FROM sqlite_master WHERE name = 'parent_names'"))!, StringComparison.Ordinal);
        await AssertEnforcedAsync(scratch, "people");
        Assert.Equal("1", await ReadAsync(scratch, "SELECT count(*) FROM schema_migrations WHERE version = '0100_rename'"));

        await MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, Rename);

        Assert.True(await ExistsAsync(scratch, "parent"));
        Assert.False(await ExistsAsync(scratch, "people"));
        Assert.Equal("parent", await TableOfIndexAsync(scratch));
        Assert.Equal("parent", await TargetOfForeignKeyAsync(scratch));
        Assert.Equal("2", await ReadAsync(scratch, "SELECT count(*) FROM parent_names"));
        Assert.Equal("0", await ReadAsync(scratch, "SELECT count(*) FROM schema_migrations WHERE version = '0100_rename'"));
        await AssertEnforcedAsync(scratch, "parent");
    }

    [SkippableTheory(DisplayName = "the engine's error for a missing source, an existing target or the same name rolls the unit back with its version")]
    [InlineData("sqlite", "missing", "x")]
    [InlineData("sqlite", "parent", "child")]
    [InlineData("sqlite", "parent", "parent")]
    [InlineData("postgres", "missing", "x")]
    [InlineData("postgres", "parent", "child")]
    [InlineData("postgres", "parent", "parent")]
    public async Task An_engine_error_rolls_back(string provider, string from, string to)
    {
        await using var scratch = await SeededAsync(provider);
        var version = MigrationContribution.Of(
            "0200_fails", Reversibility.Reversible, [new RenameTable("parent", "staging"), new RenameTable(from, to)]);

        await Assert.ThrowsAnyAsync<DbException>(() => MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [version]));

        Assert.True(await ExistsAsync(scratch, "parent"));
        Assert.False(await ExistsAsync(scratch, "staging"));
        Assert.Equal("2", await ReadAsync(scratch, "SELECT count(*) FROM parent"));
        Assert.Equal("0", await ReadAsync(scratch, "SELECT count(*) FROM schema_migrations WHERE version = '0200_fails'"));
        Assert.Equal("parent", await TargetOfForeignKeyAsync(scratch));
    }
}
