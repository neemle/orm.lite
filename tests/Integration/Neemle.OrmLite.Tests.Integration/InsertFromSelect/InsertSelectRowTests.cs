using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Integration.InsertFromSelect.Sel;

namespace Neemle.OrmLite.Tests.Integration.InsertFromSelect;

// ORML-285 I1 on a real engine: InsertSelect inserts exactly the rows its source select yields, the same on SQLite and on
// PostgreSQL: each term, the filter (with the engine's NULL logic), inner, left and self joins, a join condition that also
// holds a literal, and DISTINCT. The expected rows are listed in each test; the source is unchanged, the target holds exactly
// those rows, and the statement event of the op reports the rows it inserted.
public sealed class InsertSelectRowTests
{
    private static readonly string[] Target = ["id", "label", "n"];

    [SkippableTheory(DisplayName = "ORML-285 AC5 AC6 AC14 a projection of columns and terms inserts every source row by position, the source is unchanged, and the event reports the rows inserted")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Every_row_by_position(string engine)
    {
        await using var db = await SeedAsync(engine);
        var source = await RowsAsync(db, "sel_src", "id", "name", "kind", "rank");

        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("id", "label", "n"),
            SelectSource.From("sel_src", "s").Select(Q("s", "id"), ColumnValue.Lower(Q("s", "name")), Q("s", "rank"))));

        Assert.Equal(Sorted("1|ann|5", "2|bob|15", "3|~|7", "4|dan|~", "5|ann|20"), await RowsAsync(db, "sel_tgt", Target));
        Assert.Equal(source, await RowsAsync(db, "sel_src", "id", "name", "kind", "rank"));
        Assert.Equal(5, await db.CountAsync("sel_tgt"));
        var run = Assert.Single(Inserts(db, "sel_tgt"));
        Assert.Equal(5, run.RowsAffected);
        Assert.Null(run.Error);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC6 AC7 a literal, a function of columns, coalesce and the null literal are projected by position, and a filter keeps only the rows it is true for: NULL is not true")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Terms_and_a_filter(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("id", "label", "n"),
            SelectSource.From("sel_src", "s")
                .Select(Q("s", "id"), ColumnValue.Coalesce(Q("s", "name"), T("(none)")), ColumnValue.Length(Q("s", "kind")))
                .Where(ColumnPredicate.Greater(Q("s", "rank"), I(6)))));

        // rank 5 is not greater than 6, rank NULL is not true: ids 2, 3 and 5 only.
        Assert.Equal(Sorted("2|bob|1", "3|(none)|1", "5|ann|1"), await RowsAsync(db, "sel_tgt", Target));
        Assert.Equal(3, Assert.Single(Inserts(db, "sel_tgt")).RowsAffected);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC7 a predicate over qualified columns with In, And, Or and Not, and an Always filter, decide exactly the rows listed")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Predicate_forms(string engine)
    {
        await using var db = await SeedAsync(engine);
        var pick = ColumnPredicate.Or(
            ColumnPredicate.In(Q("s", "id"), I(1), I(2)),
            ColumnPredicate.And(ColumnPredicate.IsNull(Q("s", "name")), ColumnPredicate.Not(ColumnPredicate.Equal(Q("s", "kind"), T("y")))));

        await db.ApplyAsync(b => b
            .InsertSelect("sel_tgt", Cols("id"), SelectSource.From("sel_src", "s").Select(Q("s", "id")).Where(pick))
            .InsertSelect("sel_tgt", Cols("n"), SelectSource.From("sel_src", "s").Select(Q("s", "id")).Where(ColumnPredicate.Always())));

        Assert.Equal(Sorted("1|~|~", "2|~|~", "3|~|~", "~|~|1", "~|~|2", "~|~|3", "~|~|4", "~|~|5"), await RowsAsync(db, "sel_tgt", Target));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC8 an inner join inserts one row per match and no row for a source row without one")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Inner_join(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("id", "label"),
            SelectSource.From("sel_src", "s")
                .InnerJoin("sel_oth", "o", Eq(Q("o", "src_id"), Q("s", "id")))
                .Select(Q("s", "id"), Q("o", "tag"))));

        Assert.Equal(Sorted("1|t1|~", "1|t1b|~", "2|t2|~"), await RowsAsync(db, "sel_tgt", Target));
        Assert.Equal(3, Assert.Single(Inserts(db, "sel_tgt")).RowsAffected);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC8 a left join keeps the row of a source with no match and projects NULL for the joined side, and a condition on the joined side in ON does not drop the row")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Left_join_with_a_condition_on_the_joined_side(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("id", "label"),
            SelectSource.From("sel_src", "s")
                .LeftJoin("sel_oth", "o", ColumnPredicate.And(Eq(Q("o", "src_id"), Q("s", "id")), Eq(Q("o", "tag"), T("t1"))))
                .Select(Q("s", "id"), Q("o", "tag"))));

        // Only (1, t1) matches the whole condition: every other source row is kept with a NULL tag, and (1, t1b) is not a match.
        Assert.Equal(Sorted("1|t1|~", "2|~|~", "3|~|~", "4|~|~", "5|~|~"), await RowsAsync(db, "sel_tgt", Target));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC8 the same condition in WHERE instead of ON turns the left join into an inner one, which is why the join takes a predicate")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_filter_on_the_joined_side_drops_the_unmatched_rows(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("id", "label"),
            SelectSource.From("sel_src", "s")
                .LeftJoin("sel_oth", "o", Eq(Q("o", "src_id"), Q("s", "id")))
                .Select(Q("s", "id"), Q("o", "tag"))
                .Where(Eq(Q("o", "tag"), T("t1")))));

        Assert.Equal(Sorted("1|t1|~"), await RowsAsync(db, "sel_tgt", Target));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC8 a self-join through two aliases pairs the rows of a table with the rows of the same table")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Self_join(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("id", "n"),
            SelectSource.From("sel_src", "a")
                .InnerJoin("sel_src", "b", ColumnPredicate.And(Eq(Q("a", "kind"), Q("b", "kind")), ColumnPredicate.Less(Q("a", "id"), Q("b", "id"))))
                .Select(Q("a", "id"), Q("b", "id"))));

        // kind x holds 1, 3 and 5; y and z hold one row each.
        Assert.Equal(Sorted("1|~|3", "1|~|5", "3|~|5"), await RowsAsync(db, "sel_tgt", Target));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC8 a cross join through an Always condition inserts every pairing, and two joins in one source apply in order")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Cross_and_chained_joins(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b
            .InsertSelect(
                "sel_tgt", Cols("id", "n"),
                SelectSource.From("sel_src", "a").InnerJoin("sel_oth", "o", ColumnPredicate.Always())
                    .Select(Q("a", "id"), Q("o", "id")).Where(ColumnPredicate.And(Eq(Q("a", "id"), I(5)), Eq(Q("o", "id"), I(13)))))
            .InsertSelect(
                "sel_tgt", Cols("label", "n"),
                SelectSource.From("sel_oth", "o")
                    .InnerJoin("sel_src", "s", Eq(Q("s", "id"), Q("o", "src_id")))
                    .LeftJoin("sel_src", "t", Eq(Q("t", "id"), Q("s", "rank")))
                    .Select(Q("s", "name"), Q("t", "id"))));

        Assert.Equal(
            Sorted("5|~|13", "~|Ann|5", "~|Ann|5", "~|bob|~"),
            await RowsAsync(db, "sel_tgt", Target));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC9 DISTINCT inserts each distinct projected row once, and without it the duplicates are all inserted")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Distinct(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("label"), SelectSource.From("sel_src", "s").Select(Q("s", "kind")).Distinct()));
        Assert.Equal(Sorted("~|x|~", "~|y|~", "~|z|~"), await RowsAsync(db, "sel_tgt", Target));
        Assert.Equal(3, Assert.Single(Inserts(db, "sel_tgt")).RowsAffected);

        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("n"), SelectSource.From("sel_src", "s").Select(ColumnValue.Length(Q("s", "kind")))));
        Assert.Equal(8, await db.CountAsync("sel_tgt"));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC9 DISTINCT also applies over a join and a filter, and compares a NULL as equal to a NULL")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Distinct_over_a_join(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("id", "label"),
            SelectSource.From("sel_src", "s")
                .LeftJoin("sel_oth", "o", Eq(Q("o", "src_id"), Q("s", "id")))
                .Select(Q("o", "src_id"), Q("s", "kind"))
                .Where(ColumnPredicate.In(Q("s", "id"), I(1), I(3), I(4), I(5)))
                .Distinct()));

        // id 1 matches two tags (one row, DISTINCT); ids 3, 4, 5 have no tag: kinds x, z, x with NULL src_id: (~,x) once and (~,z).
        Assert.Equal(Sorted("1|x|~", "~|x|~", "~|z|~"), await RowsAsync(db, "sel_tgt", Target));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC5 a statement that matches no row is a successful no-op with zero rows reported")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task No_rows(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("id"), SelectSource.From("sel_src", "s").Select(Q("s", "id")).Where(Eq(Q("s", "id"), I(999)))));

        Assert.Equal(0, await db.CountAsync("sel_tgt"));
        Assert.Equal(0, Assert.Single(Inserts(db, "sel_tgt")).RowsAffected);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC5 a column left out of the target takes its default, and the op runs in declared order beside other data ops")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Default_and_order(string engine)
    {
        await using var db = await SeedAsync(engine);
        await db.ApplyAsync(b => b.CreateTable("sel_dflt", t => t
            .Column("id", ColumnType.Int64)
            .Column("note", ColumnType.Text, true, false, new StringLit("dflt"))));

        await db.ApplyAsync(b => b
            .InsertData("sel_dflt", ["id", "note"], [100L, "first"])
            .InsertSelect("sel_dflt", Cols("id"), SelectSource.From("sel_src", "s").Select(Q("s", "id")).Where(ColumnPredicate.Less(Q("s", "id"), I(3))))
            .DeleteData("sel_dflt", "id", 1L));

        Assert.Equal(Sorted("100|first", "2|dflt"), await RowsAsync(db, "sel_dflt", "id", "note"));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC16 an alias is written bare, so a qualifier in another case than the alias still names it on both engines, and the event text shows it unquoted")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task An_alias_is_written_bare(string engine)
    {
        await using var db = await SeedAsync(engine);

        // The alias is Src and the qualifier is spelled src: bare names fold to one name (as the engines do for any bare name),
        // which a quoted alias "Src" would not (PostgreSQL keeps the case of a quoted name).
        await db.ApplyAsync(b => b.InsertSelect(
            "sel_tgt", Cols("id"), SelectSource.From("sel_src", "Src").Select(Q("src", "id"))));

        Assert.Equal(5, await db.CountAsync("sel_tgt"));
        Assert.Contains(" FROM \"sel_src\" Src", Assert.Single(Inserts(db, "sel_tgt")).Text, StringComparison.Ordinal);
    }
}
