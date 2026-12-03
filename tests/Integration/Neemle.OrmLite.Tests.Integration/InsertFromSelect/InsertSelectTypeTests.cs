using System.Text.RegularExpressions;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.DataOps;
using Npgsql;
using static Neemle.OrmLite.Tests.Integration.InsertFromSelect.Sel;

namespace Neemle.OrmLite.Tests.Integration.InsertFromSelect;

// ORML-285 I2 on a real engine: what the library writes for a term arrives in the target column as the same term yields in a
// SELECT on that engine, with no cast written by the library (ADR points 4 and 5). Same-type columns copy exactly, a literal
// of every kind reaches a column of its type, and the cases where the engines differ are pinned as they behave today, per
// engine, never asserted equal: a mismatch PostgreSQL refuses and SQLite stores by affinity, a literal under DISTINCT (which
// PostgreSQL types as text before it reads the target column), and the JSON member read in each order. These are the first
// red checks R4 and R7 of the plan.
public sealed class InsertSelectTypeTests
{
    private static readonly Guid Ident = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    private static readonly DateTime Moment = new(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);

    private const decimal Wide = 123456789012345678.0123456789m;

    private static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("typed_src", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("t", ColumnType.Text)
                .Column("big", ColumnType.Int64)
                .DecimalColumn("d", 12, 2)
                .DecimalColumn("wide", 28, 10)
                .Column("flag", ColumnType.Bool)
                .Column("u", ColumnType.Uuid)
                .Column("at", ColumnType.Timestamp)
                .JsonbColumn("doc"))
            .CreateTable("typed_tgt", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("t", ColumnType.Text)
                .Column("big", ColumnType.Int64)
                .DecimalColumn("d", 12, 2)
                .DecimalColumn("wide", 28, 10)
                .Column("flag", ColumnType.Bool)
                .Column("u", ColumnType.Uuid)
                .Column("at", ColumnType.Timestamp)
                .JsonbColumn("doc"))
            .InsertData(
                "typed_src", ["id", "t", "big", "d", "wide", "flag", "u", "at", "doc"],
                [1L, "héllo 'wörld'", long.MaxValue, 1.50m, Wide, true, Ident, Moment, "{\"s\": \"hello\", \"n\": 7.5, \"b\": true, \"big\": 12345678901234567890}"],
                [2L, null, long.MinValue, -0.05m, null, false, null, null, null]));
        return db;
    }

    private static readonly string[] All = ["id", "t", "big", "d", "wide", "flag", "u", "at", "doc"];

    [SkippableTheory(DisplayName = "ORML-285 AC11 same-type columns copy exactly: text, 64-bit integers at the extremes, decimals beyond double precision with their scale, booleans, uuids, moments, a JSON document and NULLs")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Same_type_columns_copy_exactly(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "typed_tgt", Cols(All),
            SelectSource.From("typed_src", "s").Select(All.Select(c => Q("s", c)).ToArray())));

        Assert.Equal(await RowsAsync(db, "typed_src", All), await RowsAsync(db, "typed_tgt", All));
        // Not only equal to the source: the values are the ones written, which the engine's own predicates select.
        Assert.Equal(new[] { 1L }, await db.IdsAsync("typed_tgt", ColumnPredicate.Equal(ColumnValue.Column("wide"), ColumnValue.Decimal(Wide))));
        Assert.Equal(new[] { 1L }, await db.IdsAsync("typed_tgt", ColumnPredicate.Equal(ColumnValue.Column("d"), ColumnValue.Decimal(1.5m))));
        Assert.Equal(new[] { 1L }, await db.IdsAsync("typed_tgt", ColumnPredicate.Equal(ColumnValue.Column("big"), I(long.MaxValue))));
        Assert.Equal(new[] { 1L }, await db.IdsAsync("typed_tgt", ColumnPredicate.Equal(ColumnValue.Column("u"), ColumnValue.Uuid(Ident))));
        Assert.Equal(new[] { 1L }, await db.IdsAsync("typed_tgt", ColumnPredicate.Equal(ColumnValue.Column("at"), ColumnValue.Timestamp(Moment))));
        Assert.Equal(new[] { 2L }, await db.IdsAsync("typed_tgt", ColumnPredicate.IsNull(ColumnValue.Column("doc"))));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC6 AC11 a literal of every kind in the projection reaches a column of its type exactly, with no cast written, the same on both engines")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Literals_reach_typed_columns(string engine)
    {
        await using var db = await SeedAsync(engine);
        var one = ColumnPredicate.Equal(ColumnValue.Column("id"), I(7));

        await db.ApplyAsync(b => b.InsertSelect(
            "typed_tgt", Cols("id", "t", "big", "d", "wide", "flag", "u", "at"),
            SelectSource.From("typed_src", "s")
                .Select(I(7), T("it's \\ \"quoted\""), I(long.MinValue), ColumnValue.Decimal(1.50m), ColumnValue.Decimal(Wide), ColumnValue.Bool(true),
                    ColumnValue.Uuid(Ident), ColumnValue.Timestamp(Moment))
                .Where(Eq(Q("s", "id"), I(1)))));

        Assert.Equal(new[] { 7L }, await db.IdsAsync("typed_tgt", ColumnPredicate.And(one, ColumnPredicate.Equal(ColumnValue.Column("t"), T("it's \\ \"quoted\"")))));
        Assert.Equal(new[] { 7L }, await db.IdsAsync("typed_tgt", ColumnPredicate.And(one, ColumnPredicate.Equal(ColumnValue.Column("big"), I(long.MinValue)))));
        Assert.Equal(new[] { 7L }, await db.IdsAsync("typed_tgt", ColumnPredicate.And(one, ColumnPredicate.Equal(ColumnValue.Column("d"), ColumnValue.Decimal(1.5m)))));
        Assert.Equal(new[] { 7L }, await db.IdsAsync("typed_tgt", ColumnPredicate.And(one, ColumnPredicate.Equal(ColumnValue.Column("wide"), ColumnValue.Decimal(Wide)))));
        Assert.Equal(new[] { 7L }, await db.IdsAsync("typed_tgt", ColumnPredicate.And(one, ColumnPredicate.Equal(ColumnValue.Column("flag"), ColumnValue.Bool(true)))));
        Assert.Equal(new[] { 7L }, await db.IdsAsync("typed_tgt", ColumnPredicate.And(one, ColumnPredicate.Equal(ColumnValue.Column("u"), ColumnValue.Uuid(Ident)))));
        Assert.Equal(new[] { 7L }, await db.IdsAsync("typed_tgt", ColumnPredicate.And(one, ColumnPredicate.Equal(ColumnValue.Column("at"), ColumnValue.Timestamp(Moment)))));
        Assert.DoesNotContain("::", Assert.Single(Inserts(db, "typed_tgt")).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("CAST", Assert.Single(Inserts(db, "typed_tgt")).Text, StringComparison.OrdinalIgnoreCase);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC11 the null literal reaches a column of any type as NULL, and the current moment reaches a timestamp column, without DISTINCT, on both engines")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Null_and_now(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "typed_tgt", Cols("id", "t", "big", "u", "at", "doc"),
            SelectSource.From("typed_src", "s")
                .Select(I(9), ColumnValue.NullLiteral(), ColumnValue.NullLiteral(), ColumnValue.NullLiteral(), ColumnValue.Now(), ColumnValue.NullLiteral())
                .Where(Eq(Q("s", "id"), I(1)))));

        Assert.Equal(new[] { 9L }, await db.IdsAsync("typed_tgt", ColumnPredicate.And(
            ColumnPredicate.IsNull(ColumnValue.Column("t")), ColumnPredicate.IsNull(ColumnValue.Column("u")),
            ColumnPredicate.IsNotNull(ColumnValue.Column("at")), ColumnPredicate.IsNull(ColumnValue.Column("doc")))));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC9 AC11 R4: under DISTINCT PostgreSQL reads an untyped literal as text, so a uuid, a moment or the null literal into a column of another type is refused by the engine and the unit rolls back, while SQLite stores them; a column or a number or boolean literal is fine on both")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Distinct_and_untyped_literals(string engine)
    {
        await using var db = await SeedAsync(engine);
        InsertSelectDistinct(db, 100, "u", ColumnValue.Uuid(Ident), out var uuid);
        InsertSelectDistinct(db, 101, "at", ColumnValue.Timestamp(Moment), out var moment);
        InsertSelectDistinct(db, 102, "big", ColumnValue.NullLiteral(), out var nothing);

        if (engine == "postgres")
        {
            foreach (var op in new[] { uuid, moment, nothing })
            {
                var refusal = await Assert.ThrowsAnyAsync<PostgresException>(() => db.ApplyAsync(op));
                Assert.Equal("42804", refusal.SqlState);
            }
            Assert.Equal(0, await db.CountAsync("typed_tgt"));
        }
        else
        {
            foreach (var op in new[] { uuid, moment, nothing }) await db.ApplyAsync(op);
            Assert.Equal(3, await db.CountAsync("typed_tgt"));
        }

        // A number, a boolean, text and a column are typed before DISTINCT looks at them: both engines accept them.
        await db.ApplyAsync(b => b.InsertSelect(
            "typed_tgt", Cols("id", "t", "d", "flag"),
            SelectSource.From("typed_src", "s").Select(I(50), T("x"), ColumnValue.Decimal(2.25m), ColumnValue.Bool(false)).Distinct()));
        await db.ApplyAsync(b => b.InsertSelect(
            "typed_tgt", Cols("id", "u", "at"), SelectSource.From("typed_src", "s").Select(I(51), Q("s", "u"), Q("s", "at")).Where(Eq(Q("s", "id"), I(1))).Distinct()));
        Assert.Equal(new[] { 50L }, await db.IdsAsync("typed_tgt", ColumnPredicate.Equal(ColumnValue.Column("d"), ColumnValue.Decimal(2.25m))));
        Assert.Contains(51L, await db.IdsAsync("typed_tgt", ColumnPredicate.Equal(ColumnValue.Column("u"), ColumnValue.Uuid(Ident))));
    }

    private static void InsertSelectDistinct(DataOpDb db, long id, string column, ColumnValue term, out Node op) =>
        op = new MigrationBuilder(db.Db.Provider)
            .InsertSelect("typed_tgt", Cols("id", column), SelectSource.From("typed_src", "s").Select(I(id), term).Distinct()).Nodes[0];

    [SkippableTheory(DisplayName = "ORML-285 AC11 a mismatch the engine refuses fails the unit with the engine's error and nothing is inserted; the engine that accepts it by affinity is recorded, not asserted equal")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_mismatch_is_the_engines(string engine)
    {
        await using var db = await SeedAsync(engine);
        var literal = new MigrationBuilder(db.Db.Provider)
            .InsertSelect("typed_tgt", Cols("id", "big"), SelectSource.From("typed_src", "s").Select(Q("s", "id"), ColumnValue.Text("abc")).Where(Eq(Q("s", "id"), I(1)))).Nodes[0];
        var column = new MigrationBuilder(db.Db.Provider)
            .InsertSelect("typed_tgt", Cols("id", "big"), SelectSource.From("typed_src", "s").Select(I(5), Q("s", "u")).Where(Eq(Q("s", "id"), I(1)))).Nodes[0];

        if (engine == "postgres")
        {
            // An untyped literal is read as the column's type, and 'abc' is no bigint; a uuid column is not a bigint at all.
            Assert.Equal("22P02", (await Assert.ThrowsAnyAsync<PostgresException>(() => db.ApplyAsync(literal))).SqlState);
            Assert.Equal("42804", (await Assert.ThrowsAnyAsync<PostgresException>(() => db.ApplyAsync(column))).SqlState);
            Assert.Equal(0, await db.CountAsync("typed_tgt"));
        }
        else
        {
            // SQLite stores a text that is not a number in an integer-affinity column as it is: the engine's leniency.
            await db.ApplyAsync(literal);
            Assert.Equal("text", await db.Scratch.ScalarAsync("SELECT typeof(big) FROM typed_tgt"));
            Assert.Equal("abc", await db.Scratch.ScalarAsync("SELECT big FROM typed_tgt"));
            await db.ApplyAsync(column);
            Assert.Equal(2, await db.CountAsync("typed_tgt"));
        }
    }

    [SkippableTheory(DisplayName = "ORML-285 AC6 AC11 R7: a JSON member read in Text order reaches a text column, and the Number and Boolean orders reach a numeric and a boolean column, recorded per engine without a rewrite")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Json_reads_are_projected(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "typed_tgt", Cols("id", "t", "d", "flag"),
            SelectSource.From("typed_src", "s")
                .Select(Q("s", "id"),
                    ColumnValue.JsonKeyValue("doc", new JsonKey("s")),
                    ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number),
                    ColumnValue.JsonKeyValue("doc", new JsonKey("b"), JsonValueOrder.Boolean))
                .Where(Eq(Q("s", "id"), I(1)))));

        Assert.Equal(new[] { 1L }, await db.IdsAsync("typed_tgt", ColumnPredicate.Equal(ColumnValue.Column("t"), T("hello"))));
        Assert.Equal(new[] { 1L }, await db.IdsAsync("typed_tgt", ColumnPredicate.Equal(ColumnValue.Column("d"), ColumnValue.Decimal(7.5m))));
        Assert.Equal(new[] { 1L }, await db.IdsAsync("typed_tgt", ColumnPredicate.Equal(ColumnValue.Column("flag"), ColumnValue.Bool(true))));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC13 NewUuid writes one distinct canonical lower-case version-4 uuid per row, in a uuid column and in a text column, never one value hoisted for the statement")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task New_uuid_per_row(string engine)
    {
        await using var db = await SeedAsync(engine);
        await db.ApplyAsync(b => b.CreateTable("uuid_tgt", t => t
            .Column("n", ColumnType.Int64)
            .Column("id", ColumnType.Uuid)
            .Column("as_text", ColumnType.Text)));

        // 16 rows: the cross product of two rows four times, every one a different row of the statement.
        await db.ApplyAsync(b => b.InsertSelect(
            "uuid_tgt", Cols("n", "id", "as_text"),
            SelectSource.From("typed_src", "a")
                .InnerJoin("typed_src", "b", ColumnPredicate.Always())
                .InnerJoin("typed_src", "c", ColumnPredicate.Always())
                .InnerJoin("typed_src", "d", ColumnPredicate.Always())
                .Select(ColumnValue.Integer(1), ColumnValue.NewUuid(), ColumnValue.NewUuid())));

        var rows = await RowsAsync(db, "uuid_tgt", "id", "as_text");
        Assert.Equal(16, rows.Count);
        var ids = rows.Select(r => r.Split('|')[0]).ToList();
        var texts = rows.Select(r => r.Split('|')[1]).ToList();
        var version4 = new Regex("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$");
        Assert.All(ids.Concat(texts), id => Assert.Matches(version4, id));
        Assert.Equal(32, ids.Concat(texts).Distinct(StringComparer.Ordinal).Count());
    }

    [SkippableTheory(DisplayName = "ORML-285 AC13 NewUuid is also a SET value of UpdateData: every updated row gets its own value")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task New_uuid_as_a_set_value(string engine)
    {
        await using var db = await Sel.SeedAsync(engine);
        await db.ApplyAsync(b => b.CreateTable("set_uuid", t => t.Column("n", ColumnType.Int64).Column("id", ColumnType.Uuid))
            .InsertData("set_uuid", ["n"], [1L], [2L], [3L]));

        await db.ApplyAsync(b => b.UpdateData("set_uuid", [ColumnAssignment.Set("id", ColumnValue.NewUuid())], ColumnPredicate.Always()));

        var ids = (await RowsAsync(db, "set_uuid", "id")).Distinct(StringComparer.Ordinal).ToList();
        Assert.Equal(3, ids.Count);
        Assert.All(ids, id => Assert.Matches("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", id));
    }
}
