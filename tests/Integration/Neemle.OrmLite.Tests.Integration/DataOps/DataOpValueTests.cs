using System.Globalization;
using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Integration.DataOps.Dop;

namespace Neemle.OrmLite.Tests.Integration.DataOps;

// ORML-284 I2 on a real engine: every kind of term as a SET value stores the same value on SQLite and on PostgreSQL, a value
// is read back by the typed predicate that would select it (so the same check runs on both engines), and hostile text and a
// hostile column name are data. The JSON member read as a SET value in each order is pinned here first (ARCH risk R5).
public sealed class DataOpValueTests
{
    private static readonly Guid Ident = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    private static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("dop_typed", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("t", ColumnType.Text)
                .Column("big", ColumnType.Int64)
                .DecimalColumn("d", 12, 2)
                .DecimalColumn("wide", 28, 10)
                .Column("flag", ColumnType.Bool)
                .Column("u", ColumnType.Uuid)
                .Column("at", ColumnType.Timestamp)
                .Column("len", ColumnType.Int32)
                .JsonbColumn("doc"))
            .InsertData("dop_typed", ["id", "t", "big", "d", "wide", "flag", "u", "at", "len", "doc"],
                [1L, null, null, null, null, null, null, null, null, "{\"s\": \"hello\", \"n\": 7, \"b\": true}"],
                [2L, "Mixed Case", null, null, null, null, null, null, null, null],
                [3L, null, null, null, null, null, null, null, null, null],
                [4L, "ÄÖü", null, null, null, null, null, null, null, null]));
        return db;
    }

    private static async Task<string?> TextAsync(DataOpDb db, string sql) => await db.Scratch.ScalarAsync(sql);

    [SkippableTheory(DisplayName = "ORML-284 AC4 text, whole numbers at the extremes, booleans, uuids and decimals as SET values are stored exactly, the same on both engines")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Literals_are_stored_exactly(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b
            .UpdateData("dop_typed", [
                Set("t", T("héllo wörld")), Set("big", I(long.MaxValue)), Set("d", ColumnValue.Decimal(1.50m)),
                Set("wide", ColumnValue.Decimal(123456789012345678.0123456789m)), Set("flag", ColumnValue.Bool(true)),
                Set("u", ColumnValue.Uuid(Ident))], IdIs(1))
            .UpdateData("dop_typed", [Set("big", I(long.MinValue)), Set("flag", ColumnValue.Bool(false)), Set("d", ColumnValue.Decimal(-0.05m))], IdIs(2)));

        Assert.Equal(Ids(1L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("t"), T("héllo wörld"))));
        Assert.Equal(Ids(1L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("big"), I(long.MaxValue))));
        Assert.Equal(Ids(2L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("big"), I(long.MinValue))));
        Assert.Equal(Ids(1L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("d"), ColumnValue.Decimal(1.5m))));
        Assert.Equal(Ids(1L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("wide"), ColumnValue.Decimal(123456789012345678.0123456789m))));
        Assert.Equal(Ids(1L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("flag"), ColumnValue.Bool(true))));
        Assert.Equal(Ids(2L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("flag"), ColumnValue.Bool(false))));
        Assert.Equal(Ids(1L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("u"), ColumnValue.Uuid(Ident))));
        Assert.Equal(Ids(2L), await db.IdsAsync("dop_typed", ColumnPredicate.Less(C("d"), ColumnValue.Decimal(0m))));

        // The scale of a decimal is kept: 1.50 reads back as 1.50 and the 28 digits as they were written.
        Assert.Equal("1.50", await TextAsync(db, "SELECT CAST(d AS text) FROM dop_typed WHERE id = 1"));
        Assert.Equal("123456789012345678.0123456789", await TextAsync(db, "SELECT CAST(wide AS text) FROM dop_typed WHERE id = 1"));
        Assert.Equal("-0.05", await TextAsync(db, "SELECT CAST(d AS text) FROM dop_typed WHERE id = 2"));
        Assert.Equal(long.MaxValue.ToString(CultureInfo.InvariantCulture), await TextAsync(db, "SELECT CAST(big AS text) FROM dop_typed WHERE id = 1"));
    }

    [SkippableTheory(DisplayName = "ORML-284 AC4 a moment as a UTC, an unspecified or an offset value, and Now, is stored as the same instant on both engines")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Moments_are_stored_as_one_instant(string engine)
    {
        await using var db = await SeedAsync(engine);
        var instant = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);

        await db.ApplyAsync(b => b
            .UpdateData("dop_typed", [Set("at", ColumnValue.Timestamp(instant))], IdIs(1))
            .UpdateData("dop_typed", [Set("at", ColumnValue.Timestamp(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Unspecified)))], IdIs(2))
            .UpdateData("dop_typed", [Set("at", ColumnValue.Timestamp(new DateTimeOffset(2024, 5, 6, 9, 8, 9, TimeSpan.FromHours(2))))], IdIs(3))
            .UpdateData("dop_typed", [Set("at", ColumnValue.Now())], IdIs(4)));

        Assert.Equal(Ids(1L, 2L, 3L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("at"), ColumnValue.Timestamp(instant))));
        Assert.Equal(Ids(4L), await db.IdsAsync("dop_typed", ColumnPredicate.And(
            ColumnPredicate.Greater(C("at"), ColumnValue.Timestamp(DateTime.UtcNow.AddMinutes(-5))),
            ColumnPredicate.Less(C("at"), ColumnValue.Timestamp(DateTime.UtcNow.AddMinutes(5))))));
    }

    [SkippableTheory(DisplayName = "ORML-284 AC4 Lower, Length, Coalesce and a column as SET values are computed by the engine on the row as it was")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Functions_are_computed_by_the_engine(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b
            .UpdateData("dop_typed", [Set("t", ColumnValue.Lower(C("t"))), Set("len", ColumnValue.Length(C("t")))], IdIs(2))
            .UpdateData("dop_typed", [Set("len", ColumnValue.Length(C("t")))], IdIs(4))
            .UpdateData("dop_typed", [Set("t", ColumnValue.Coalesce(C("t"), T("fallback")))], ColumnPredicate.In(C("id"), I(1), I(2), I(3)))
            .UpdateData("dop_typed", [Set("big", ColumnValue.Coalesce(C("big"), C("len"), I(-1)))], ColumnPredicate.Always()));

        Assert.Equal("mixed case|10", await TextAsync(db, "SELECT t || '|' || CAST(len AS text) FROM dop_typed WHERE id = 2"));
        // Length counts characters, not bytes, and Length reads the row as it was before the statement (t was not yet lowered).
        Assert.Equal(3, int.Parse((await TextAsync(db, "SELECT CAST(len AS text) FROM dop_typed WHERE id = 4"))!, CultureInfo.InvariantCulture));
        Assert.Equal("fallback", await TextAsync(db, "SELECT t FROM dop_typed WHERE id = 1"));
        Assert.Equal("fallback", await TextAsync(db, "SELECT t FROM dop_typed WHERE id = 3"));
        Assert.Equal("ÄÖü", await TextAsync(db, "SELECT t FROM dop_typed WHERE id = 4"));
        // The last update runs after the others in its own statement: row 2 has len 10, row 4 has 3, the others -1.
        Assert.Equal("-1|10|-1|3", string.Join("|", (await db.SnapshotAsync("dop_typed", "big")).Values));
    }

    [SkippableTheory(DisplayName = "ORML-284 AC4 hostile text, a backslash, a quote and a hostile column name are data: they are stored as written and nothing else runs")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Hostile_text_and_names_are_data(string engine)
    {
        await using var db = await SeedAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("dop_odd", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("we\"ird", ColumnType.Text))
            .InsertData("dop_odd", ["id", "we\"ird"], [1L, null], [2L, null]));
        const string Drop = "'; DROP TABLE dop_typed; --";
        const string Slash = "a\\b\\\\c'\"d";

        await db.ApplyAsync(b => b
            .UpdateData("dop_typed", [Set("t", T(Drop))], IdIs(1))
            .UpdateData("dop_typed", [Set("t", T(Slash))], IdIs(2))
            .UpdateData("dop_odd", [Set("we\"ird", T(Drop))], IdIs(1))
            .UpdateData("dop_odd", [Set("we\"ird", T(Slash))], IdIs(2)));

        Assert.Equal(Ids(1L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("t"), T(Drop))));
        Assert.Equal(Ids(2L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("t"), T(Slash))));
        Assert.Equal(Ids(1L), await db.IdsAsync("dop_odd", ColumnPredicate.Equal(C("we\"ird"), T(Drop))));
        Assert.Equal(Ids(2L), await db.IdsAsync("dop_odd", ColumnPredicate.Equal(C("we\"ird"), T(Slash))));
        Assert.Equal(4, await db.CountAsync("dop_typed"));

        // The names too: a table and a column holding a quote and a statement are one quoted name each.
        await db.ApplyAsync(b => b
            .CreateTable("q\"; DROP TABLE dop_typed; --", t => t.Column("id", ColumnType.Int64, false, true).Column("c\"; --", ColumnType.Text))
            .InsertData("q\"; DROP TABLE dop_typed; --", ["id", "c\"; --"], [1L, "x"])
            .UpdateData("q\"; DROP TABLE dop_typed; --", [Set("c\"; --", T("y"))], ColumnPredicate.Equal(C("c\"; --"), T("x"))));
        Assert.Equal(Ids(1L), await db.IdsAsync("q\"; DROP TABLE dop_typed; --", ColumnPredicate.Equal(C("c\"; --"), T("y"))));
        Assert.Equal(4, await db.CountAsync("dop_typed"));
    }

    // R5: a JSON member read in the order of its comparison is written as a comparison read; as a SET value it must store what
    // PostgreSQL stores. Whatever the engine does with each form is pinned here, and a form that is not assignable is the
    // documented limit of the item, not a silent difference.
    [SkippableTheory(DisplayName = "ORML-284 AC4 a JSON member read as text, as a number and as a boolean is a SET value that stores the member on both engines")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_json_member_is_a_set_value(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b
            .UpdateData("dop_typed", [Set("t", ColumnValue.JsonKeyValue("doc", new JsonKey("s")))], IdIs(1))
            .UpdateData("dop_typed", [Set("len", ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number))], IdIs(1))
            .UpdateData("dop_typed", [Set("flag", ColumnValue.JsonKeyValue("doc", new JsonKey("b"), JsonValueOrder.Boolean))], IdIs(1)));

        Assert.Equal("hello", await TextAsync(db, "SELECT t FROM dop_typed WHERE id = 1"));
        Assert.Equal("7", await TextAsync(db, "SELECT CAST(len AS text) FROM dop_typed WHERE id = 1"));
        Assert.Equal(Ids(1L), await db.IdsAsync("dop_typed", ColumnPredicate.Equal(C("flag"), ColumnValue.Bool(true))));
    }
}
