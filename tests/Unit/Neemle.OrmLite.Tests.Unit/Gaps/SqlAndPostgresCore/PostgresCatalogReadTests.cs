using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresCatalogReadTests
{
    private const string AttributesOfDocs =
        "SELECT a.attnum, a.attname, format_type(a.atttypid, a.atttypmod), a.attnotnull FROM \"pg_attribute\" a "
        + "WHERE a.attrelid = to_regclass('\"docs\"') AND a.attnum > 0 AND NOT a.attisdropped ORDER BY a.attnum ASC";

    private const string ForeignKeysOfDocs =
        "SELECT c.conname, c.conkey, c.confkey, (SELECT t.relname FROM pg_class t WHERE t.oid = c.confrelid), "
        + "c.confdeltype::text, c.confupdtype::text FROM \"pg_constraint\" c "
        + "WHERE c.conrelid = to_regclass('\"docs\"') AND c.contype = 'f'";

    private static PostgresCatalog Catalog(FakeDatabase database) =>
        new(PostgresProvider.Instance, new FakeConnection(database));

    private static string AttributesOfParent(string constraint) =>
        "SELECT a.attnum, a.attname, format_type(a.atttypid, a.atttypmod), a.attnotnull FROM \"pg_attribute\" a "
        + "WHERE a.attrelid = (SELECT p.confrelid FROM pg_constraint p WHERE p.conrelid = to_regclass('\"docs\"') "
        + $"AND p.conname = '{constraint}' AND p.contype = 'f') AND a.attnum > 0 AND NOT a.attisdropped "
        + "ORDER BY a.attnum ASC";

    private static DataTable Attributes(params (short Number, string Name, string Type, bool NotNull)[] columns) =>
        FakeDatabase.Rows(columns.Select(c => new (string, object?)[]
        {
            ("attnum", c.Number), ("attname", c.Name), ("type", c.Type), ("attnotnull", c.NotNull),
        }).ToArray());

    private static (string, object?)[] Key(
        string name, short[] own, short[] parent, string table, string onDelete, string onUpdate) =>
    [
        ("conname", name), ("conkey", own), ("confkey", parent), ("relname", table),
        ("confdeltype", onDelete), ("confupdtype", onUpdate),
    ];

    private static (string, object?)[] Index(
        string name, bool unique, bool partial, string vector, bool owned, string definition, int keys) =>
    [
        ("relname", name), ("indisunique", unique), ("partial", partial), ("indkey", vector), ("owned", owned),
        ("definition", definition), ("indnkeyatts", keys),
    ];

    private static void AssertRead(FakeDatabase database, params string[] texts)
    {
        Assert.Equal(texts, database.Executed.Select(e => e.Text));
        Assert.All(database.Executed, e => Assert.Empty(e.Values));
    }

    [Fact]
    [Trait("Provenance", "ORML-341 FULL R2 MUT-08")]
    public async Task Same_named_parents_can_have_different_columns()
    {
        var database = new FakeDatabase()
            .Answer(Attributes(
                (1, "author_id", "uuid", true),
                (2, "editor_id", "uuid", true)))
            .Answer(FakeDatabase.Rows(
                Key("fk_author", [1], [1], "people", "a", "a"),
                Key("fk_editor", [2], [1], "people", "a", "a")))
            .Answer(Attributes((1, "author_key", "uuid", true)))
            .Answer(Attributes((1, "editor_key", "uuid", true)));

        var keys = await Catalog(database).ForeignKeysAsync("docs");

        Assert.Equal(["author_key"], keys[0].ReferencedColumns);
        Assert.Equal(["editor_key"], keys[1].ReferencedColumns);
    }

    [Theory(DisplayName = "a view is read by name among views and materialized views, with its comment as the marker")]
    [InlineData("v1")]
    [InlineData(null)]
    public async Task A_view_is_read(string? comment)
    {
        var database = new FakeDatabase().Answer(FakeDatabase.Rows([("comment", comment)]));

        var view = await Catalog(database).ViewAsync("docs");

        Assert.Equal(new CatalogView("docs", comment), view);
        AssertRead(database,
            "SELECT obj_description(to_regclass('\"docs\"'), 'pg_class') FROM \"pg_class\" c "
            + "WHERE c.oid = to_regclass('\"docs\"') AND c.relkind IN ('v', 'm')");
    }

    [Fact(DisplayName = "a view that is not there reads as null")]
    public async Task A_missing_view_is_null() => Assert.Null(await Catalog(new FakeDatabase()).ViewAsync("docs"));

    [Fact(DisplayName = "columns keep catalogue order and carry the position each holds in the primary key, include columns left out")]
    public async Task Columns_are_read_with_their_key_positions()
    {
        var database = new FakeDatabase()
            .Answer(Attributes((1, "id", "uuid", true), (2, "tenant", "bigint", true), (3, "note", "text", false)))
            .Answer(FakeDatabase.Rows([("indkey", "2 1 3"), ("indnkeyatts", 2)]));

        var columns = await Catalog(database).ColumnsAsync("docs");

        Assert.Equal(
            [
                new CatalogColumn("id", "uuid", false, 2),
                new CatalogColumn("tenant", "bigint", false, 1),
                new CatalogColumn("note", "text", true, 0),
            ],
            columns);
        AssertRead(database, AttributesOfDocs,
            "SELECT i.indkey::text, i.indnkeyatts::int4 FROM \"pg_index\" i "
            + "WHERE i.indrelid = to_regclass('\"docs\"') AND i.indisprimary");
    }

    [Fact(DisplayName = "a table without a primary key puts no column in a key")]
    public async Task A_table_without_a_primary_key_has_no_key_positions()
    {
        var database = new FakeDatabase().Answer(Attributes((1, "id", "uuid", true)));

        var columns = await Catalog(database).ColumnsAsync("docs");

        Assert.Equal([new CatalogColumn("id", "uuid", false, 0)], columns);
    }

    [Fact(DisplayName = "indexes are the ones no constraint owns, in ordinal name order, with their key terms only")]
    public async Task Indexes_are_read()
    {
        var database = new FakeDatabase()
            .Answer(Attributes((1, "id", "uuid", true), (2, "tenant", "bigint", true), (3, "note", "text", false)))
            .Answer(FakeDatabase.Rows(
                Index("z_lookup", false, false, "2 3", false, "def z", 1),
                Index("a_owned", true, false, "1", true, "def owned", 1),
                Index("a_first", false, true, "3", false, "def a", 1),
                Index("B_live", true, true, "0 1", false, "def b", 2)));

        var indexes = await Catalog(database).IndexesAsync("docs");

        Assert.Equal(["B_live", "a_first", "z_lookup"], indexes.Select(i => i.Name));
        Assert.Equal([true, false, false], indexes.Select(i => i.Unique));
        Assert.Equal([true, true, false], indexes.Select(i => i.Partial));
        Assert.Equal(["def b", "def a", "def z"], indexes.Select(i => i.Definition));
        Assert.Equal(["<expression>", "id"], indexes[0].Terms);
        Assert.Equal(["note"], indexes[1].Terms);
        Assert.Equal(["tenant"], indexes[2].Terms);
        AssertRead(database, AttributesOfDocs,
            "SELECT (SELECT c.relname FROM pg_class c WHERE c.oid = i.indexrelid), i.indisunique, "
            + "i.indpred IS NOT NULL, i.indkey::text, EXISTS (SELECT 1 FROM pg_constraint k "
            + "WHERE k.conindid = i.indexrelid AND k.contype IN ('p', 'u')), pg_get_indexdef(i.indexrelid), "
            + "i.indnkeyatts::int4 FROM \"pg_index\" i "
            + "WHERE i.indrelid = to_regclass('\"docs\"') AND NOT i.indisprimary");
    }

    [Theory(DisplayName = "each constraint letter of the catalogue reads as its own kind, and an unknown letter as no constraint")]
    [InlineData("p", CatalogConstraintKind.PrimaryKey)]
    [InlineData("f", CatalogConstraintKind.ForeignKey)]
    [InlineData("u", CatalogConstraintKind.Unique)]
    [InlineData("c", CatalogConstraintKind.Check)]
    [InlineData("x", CatalogConstraintKind.Exclusion)]
    [InlineData("t", CatalogConstraintKind.ConstraintTrigger)]
    [InlineData("n", CatalogConstraintKind.NotNull)]
    [InlineData("z", null)]
    [InlineData("pk", null)]
    [InlineData(null, null)]
    [InlineData("a", null)]
    [InlineData("d", null)]
    [InlineData("m", null)]
    [InlineData("o", null)]
    [InlineData("s", null)]
    [InlineData("w", null)]
    public async Task Constraint_letters_are_decoded(string? letter, CatalogConstraintKind? kind)
    {
        var database = new FakeDatabase().Answer(FakeDatabase.Rows([("contype", letter)]));

        var constraint = await Catalog(database).ConstraintAsync("docs", "held");

        Assert.Equal(kind is { } known ? new CatalogConstraint("held", known) : null, constraint);
        AssertRead(database,
            "SELECT c.contype::text FROM \"pg_constraint\" c WHERE c.conrelid = to_regclass('\"docs\"') "
            + "AND c.conname = 'held' AND c.contype IN ('p', 'f', 'u', 'c', 'x', 't', 'n')");
    }

    [Fact(DisplayName = "foreign keys are named, ordered and resolved to the column names of both tables")]
    public async Task Foreign_keys_are_read()
    {
        var database = new FakeDatabase()
            .Answer(Attributes((1, "id", "uuid", true), (2, "author_id", "uuid", true), (3, "editor_id", "uuid", false)))
            .Answer(FakeDatabase.Rows(
                Key("fk_z_editor", [3], [1], "people", "r", "a"),
                Key("fk_a_author", [2, 1], [2, 1], "authors", "c", "n")))
            .Answer(Attributes((1, "person_id", "uuid", true)))
            .Answer(Attributes((1, "a_id", "uuid", true), (2, "a_tenant", "uuid", true)));

        var keys = await Catalog(database).ForeignKeysAsync("docs");

        Assert.Equal(["fk_a_author", "fk_z_editor"], keys.Select(k => k.Name));
        Assert.Equal(["author_id", "id"], keys[0].Columns);
        Assert.Equal("authors", keys[0].ReferencedTable);
        Assert.Equal(["a_tenant", "a_id"], keys[0].ReferencedColumns);
        Assert.Equal(ReferentialAction.Cascade, keys[0].OnDelete);
        Assert.Equal(ReferentialAction.SetNull, keys[0].OnUpdate);
        Assert.Equal(["editor_id"], keys[1].Columns);
        Assert.Equal("people", keys[1].ReferencedTable);
        Assert.Equal(["person_id"], keys[1].ReferencedColumns);
        Assert.Equal(ReferentialAction.Restrict, keys[1].OnDelete);
        Assert.Equal(ReferentialAction.NoAction, keys[1].OnUpdate);
        AssertRead(database, AttributesOfDocs, ForeignKeysOfDocs,
            AttributesOfParent("fk_z_editor"), AttributesOfParent("fk_a_author"));
    }

    [Fact(DisplayName = "foreign keys are listed in ordinal name order, a capital before a small letter")]
    public async Task Foreign_keys_are_ordered_ordinally()
    {
        var database = new FakeDatabase()
            .Answer(Attributes((1, "id", "uuid", true)))
            .Answer(FakeDatabase.Rows(
                Key("fk_a", [1], [1], "people", "a", "a"),
                Key("FK_b", [1], [1], "people", "a", "a")))
            .Answer(Attributes((1, "id", "uuid", true)))
            .Answer(Attributes((1, "id", "uuid", true)));

        var keys = await Catalog(database).ForeignKeysAsync("docs");

        Assert.Equal(["FK_b", "fk_a"], keys.Select(k => k.Name));
    }

    [Fact(DisplayName = "a constraint name the catalogue returns is quoted as a literal when its parent is read, its apostrophe doubled")]
    public async Task A_name_from_the_catalogue_is_escaped()
    {
        var database = new FakeDatabase()
            .Answer(Attributes((1, "id", "uuid", true)))
            .Answer(FakeDatabase.Rows(Key("owner's_fk", [1], [1], "people", "a", "a")))
            .Answer(Attributes((1, "id", "uuid", true)));

        var key = Assert.Single(await Catalog(database).ForeignKeysAsync("docs"));

        Assert.Equal("owner's_fk", key.Name);
        AssertRead(database, AttributesOfDocs, ForeignKeysOfDocs, AttributesOfParent("owner''s_fk"));
    }

    [Fact(DisplayName = "a constraint name asked for is quoted as a literal, its apostrophe doubled")]
    public async Task A_name_asked_for_is_escaped()
    {
        var database = new FakeDatabase();

        await Catalog(database).ConstraintAsync("docs", "owner's_fk");

        AssertRead(database,
            "SELECT c.contype::text FROM \"pg_constraint\" c WHERE c.conrelid = to_regclass('\"docs\"') "
            + "AND c.conname = 'owner''s_fk' AND c.contype IN ('p', 'f', 'u', 'c', 'x', 't', 'n')");
    }

    [Theory(DisplayName = "each referential action letter reads as its own action on delete and on update")]
    [InlineData("c", ReferentialAction.Cascade)]
    [InlineData("n", ReferentialAction.SetNull)]
    [InlineData("a", ReferentialAction.NoAction)]
    [InlineData("r", ReferentialAction.Restrict)]
    public async Task Action_letters_are_decoded(string letter, ReferentialAction action)
    {
        var database = new FakeDatabase()
            .Answer(Attributes((1, "id", "uuid", true)))
            .Answer(FakeDatabase.Rows(Key("fk", [1], [1], "people", letter, letter)))
            .Answer(Attributes((1, "id", "uuid", true)));

        var key = Assert.Single(await Catalog(database).ForeignKeysAsync("docs"));

        Assert.Equal(action, key.OnDelete);
        Assert.Equal(action, key.OnUpdate);
    }

    [Theory(DisplayName = "a letter with no ReferentialAction, SET DEFAULT or an unknown one, is refused on delete and on update")]
    [InlineData("d", "a", "d")]
    [InlineData("a", "d", "d")]
    [InlineData("z", "a", "z")]
    [InlineData("a", "z", "z")]
    public async Task An_action_without_a_mapping_is_refused(string onDelete, string onUpdate, string letter)
    {
        var database = new FakeDatabase()
            .Answer(Attributes((1, "id", "uuid", true)))
            .Answer(FakeDatabase.Rows(Key("fk", [1], [1], "people", onDelete, onUpdate)))
            .Answer(Attributes((1, "id", "uuid", true)));

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Catalog(database).ForeignKeysAsync("docs"));

        Assert.Equal($"the referential action code '{letter}' has no ReferentialAction.", refusal.Message);
    }

    [Fact(DisplayName = "a primary-key position is looked up by the column's catalogue number, which a dropped column leaves a gap in")]
    public async Task A_dropped_column_leaves_the_key_positions_right()
    {
        var database = new FakeDatabase()
            .Answer(Attributes((1, "id", "uuid", true), (3, "tenant", "bigint", true)))
            .Answer(FakeDatabase.Rows([("indkey", "3"), ("indnkeyatts", 1)]));

        var columns = await Catalog(database).ColumnsAsync("docs");

        Assert.Equal(
            [new CatalogColumn("id", "uuid", false, 0), new CatalogColumn("tenant", "bigint", false, 1)], columns);
    }
}
