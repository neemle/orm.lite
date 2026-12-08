using System.Globalization;
using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Integration.DataOps.Dop;

namespace Neemle.OrmLite.Tests.Integration.DataOps;

// ORML-284 review delta (TL review of the head 404f9cfe, QA findings QF-1 and QF-2): two engine differences that the item
// documents as limits, pinned as they behave today on a real SQLite and a real PostgreSQL. A pin states the behaviour of each
// engine, so a change of either one (a fix, or a regression) turns the pin red and is a decision, not a surprise.
//
// QF-1: a SQLite migration that holds a rebuild operation (AlterColumn, AddForeignKey, ...) runs with foreign_keys OFF for the
// whole unit, so a DeleteData or an UpdateData in it fires no ON DELETE / ON UPDATE action; the foreign_key_check at the end
// of the unit then rejects the migration loudly and nothing is changed. PostgreSQL runs the same migration and cascades.
// QF-2: a JSON member read in Number order and used as a SET value is a double on SQLite (53 bits); PostgreSQL reads it as a
// numeric. The text order keeps the digits on both.
public sealed class DataOpLimitTests
{
    private static async Task<string> RowsAsync(DataOpDb db, string table, string column) =>
        string.Join(",", (await db.SnapshotAsync(table, column)).Select(r => r.Key.ToString(CultureInfo.InvariantCulture) + ":" + r.Value));

    private static async Task<DataOpDb> JsonSeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("dop_lim", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("big", ColumnType.Int64)
                .Column("small", ColumnType.Int32)
                .Column("exact", ColumnType.Text)
                .JsonbColumn("doc"))
            .InsertData("dop_lim", ["id", "big", "small", "exact", "doc"],
                [1L, null, null, null, "{\"n\": 9007199254740993}"],
                [2L, null, null, null, "{\"n\": 7.5}"]));
        return db;
    }

    [SkippableTheory(DisplayName = "ORML-284 QF-2 a JSON number read in Number order as a SET value: 2^53+1 into a BIGINT column and 7.5 into an INT column are a double on SQLite and exact or rounded on PostgreSQL; the text order keeps the digits on both")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_json_number_as_a_set_value_is_a_double_on_sqlite(string engine)
    {
        await using var db = await JsonSeedAsync(engine);

        await db.ApplyAsync(b => b
            .UpdateData("dop_lim", [Set("big", ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number))], IdIs(1))
            .UpdateData("dop_lim", [Set("small", ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number))], IdIs(2))
            .UpdateData("dop_lim", [Set("exact", ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Text))], IdIs(1)));

        var big = await db.Scratch.ScalarAsync("SELECT CAST(big AS text) FROM dop_lim WHERE id = 1");
        var small = await db.Scratch.ScalarAsync("SELECT CAST(small AS text) FROM dop_lim WHERE id = 2");
        var exact = await db.Scratch.ScalarAsync("SELECT exact FROM dop_lim WHERE id = 1");

        // The text order keeps every digit on both engines: it is the way to move a whole number above 2^53.
        Assert.Equal("9007199254740993", exact);
        if (engine == "sqlite")
        {
            // A double has 53 bits: 2^53+1 reads back as 2^53, and 7.5 stays a REAL in an INT column (SQLite converts only a
            // lossless value by affinity).
            Assert.Equal("9007199254740992", big);
            Assert.Equal("7.5", small);
            Assert.Equal("real", await db.Scratch.ScalarAsync("SELECT typeof(small) FROM dop_lim WHERE id = 2"));
        }
        else
        {
            Assert.Equal("9007199254740993", big);
            Assert.Equal("8", small);
        }
    }

    private static async Task<DataOpDb> ForeignKeySeedAsync(string engine, string action)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.Scratch.ExecuteAsync("CREATE TABLE dop_p (id integer PRIMARY KEY, n integer)");
        await db.Scratch.ExecuteAsync("CREATE TABLE dop_c (id integer PRIMARY KEY, pid integer NOT NULL REFERENCES dop_p (id) " + action + ")");
        await db.Scratch.ExecuteAsync("CREATE TABLE dop_x (id integer PRIMARY KEY, v integer NOT NULL)");
        await db.Scratch.ExecuteAsync("INSERT INTO dop_p (id, n) VALUES (1, 0), (2, 0), (3, 0)");
        await db.Scratch.ExecuteAsync("INSERT INTO dop_c (id, pid) VALUES (1, 1), (2, 1), (3, 2), (4, 3)");
        await db.Scratch.ExecuteAsync("INSERT INTO dop_x (id, v) VALUES (1, 5)");
        return db;
    }

    // The rebuild operation of the unit: it rebuilds nothing that matters here (dop_x is unrelated to the keys), it is what makes
    // SQLite turn foreign_keys OFF for the unit.
    private static MigrationBuilder Rebuild(MigrationBuilder b) => b.AlterColumn("dop_x", "v", c => c.DropNotNull());

    // dop_x.v is NOT NULL until the AlterColumn of the unit is applied: a NULL insert tells whether that unit was kept.
    private static async Task<bool> RebuildWasKeptAsync(DataOpDb db)
    {
        var refused = await Record.ExceptionAsync(() => db.Scratch.ExecuteAsync("INSERT INTO dop_x (id, v) VALUES (9, NULL)"));
        return refused is null;
    }

    [SkippableTheory(DisplayName = "ORML-284 QF-1 a DeleteData in a unit with a rebuild operation fires no ON DELETE action on SQLite and the foreign key check rejects the migration with nothing changed; PostgreSQL runs it and cascades")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_delete_in_a_rebuild_unit_does_not_cascade_on_sqlite(string engine)
    {
        await using var db = await ForeignKeySeedAsync(engine, "ON DELETE CASCADE");

        // Control: with no rebuild operation in the unit the action fires on both engines (parent 3 takes its child 4 with it).
        await db.ApplyAsync(b => b.DeleteDataWhere("dop_p", IdIs(3)));
        Assert.Equal("1:0,2:0", await RowsAsync(db, "dop_p", "n"));
        Assert.Equal("1:1,2:1,3:2", await RowsAsync(db, "dop_c", "pid"));

        var apply = () => db.ApplyAsync(b => Rebuild(b).DeleteDataWhere("dop_p", IdIs(1)));
        if (engine == "sqlite")
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(apply);
            Assert.Contains("violate a foreign key", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("dop_c", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("nothing was changed", refusal.Message, StringComparison.Ordinal);
            // The unit was rolled back whole: the parent and its children stay, and the AlterColumn is not applied.
            Assert.Equal("1:0,2:0", await RowsAsync(db, "dop_p", "n"));
            Assert.Equal("1:1,2:1,3:2", await RowsAsync(db, "dop_c", "pid"));
            Assert.False(await RebuildWasKeptAsync(db));
        }
        else
        {
            await apply();
            Assert.Equal("2:0", await RowsAsync(db, "dop_p", "n"));
            Assert.Equal("3:2", await RowsAsync(db, "dop_c", "pid"));
            Assert.True(await RebuildWasKeptAsync(db));
        }
    }

    [SkippableTheory(DisplayName = "ORML-284 QF-1 an UpdateData in a unit with a rebuild operation fires no ON UPDATE action on SQLite and the foreign key check rejects the migration with nothing changed; PostgreSQL runs it and cascades")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task An_update_in_a_rebuild_unit_does_not_cascade_on_sqlite(string engine)
    {
        await using var db = await ForeignKeySeedAsync(engine, "ON UPDATE CASCADE");

        // Control: with no rebuild operation in the unit the action fires on both engines (parent 3 becomes 30, its child follows).
        await db.ApplyAsync(b => b.UpdateData("dop_p", [Set("id", I(30))], IdIs(3)));
        Assert.Equal("1:0,2:0,30:0", await RowsAsync(db, "dop_p", "n"));
        Assert.Equal("1:1,2:1,3:2,4:30", await RowsAsync(db, "dop_c", "pid"));

        var apply = () => db.ApplyAsync(b => Rebuild(b).UpdateData("dop_p", [Set("id", I(10))], IdIs(1)));
        if (engine == "sqlite")
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(apply);
            Assert.Contains("violate a foreign key", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("dop_c", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("nothing was changed", refusal.Message, StringComparison.Ordinal);
            Assert.Equal("1:0,2:0,30:0", await RowsAsync(db, "dop_p", "n"));
            Assert.Equal("1:1,2:1,3:2,4:30", await RowsAsync(db, "dop_c", "pid"));
            Assert.False(await RebuildWasKeptAsync(db));
        }
        else
        {
            await apply();
            Assert.Equal("2:0,10:0,30:0", await RowsAsync(db, "dop_p", "n"));
            Assert.Equal("1:10,2:10,3:2,4:30", await RowsAsync(db, "dop_c", "pid"));
            Assert.True(await RebuildWasKeptAsync(db));
        }
    }
}
