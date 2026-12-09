using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Integration.DataOps.Dop;

namespace Neemle.OrmLite.Tests.Integration.DataOps;

// ORML-284 I1 on a real engine: UpdateData and DeleteData by predicate decide exactly the rows the predicate is true for,
// with the engine's own NULL logic, and report the rows matched. The same body runs on SQLite and on PostgreSQL.
public sealed class DataOpRowTests
{
    private static readonly string[] Columns = ["name", "rank", "a", "b", "note"];

    private static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await DataOpDb.OpenAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("dop_rows", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("name", ColumnType.Text)
                .Column("rank", ColumnType.Int32)
                .Column("a", ColumnType.Int32)
                .Column("b", ColumnType.Int32)
                .Column("note", ColumnType.Text))
            .InsertData("dop_rows", ["id", "name", "rank", "a", "b", "note"],
                [1L, "x", 5, 1, 10, null],
                [2L, "x", 15, 2, 20, "n2"],
                [3L, null, 7, 3, 30, "n3"],
                [4L, "y", null, 4, 40, "n4"],
                [5L, "z", 20, 5, 50, null],
                [6L, "x", null, 6, 60, "n6"]));
        return db;
    }

    private static Node Update(IReadOnlyList<ColumnAssignment> set, ColumnPredicate where)
    {
        var builder = new MigrationBuilder(PostgresProviderFor());
        return builder.UpdateData("dop_rows", set, where).Nodes[0];
    }

    // The builder records the same node on both providers, so the provider the builder is made with does not matter.
    private static ISqlProvider PostgresProviderFor() => Neemle.OrmLite.Postgres.PostgresProvider.Instance;

    private static Node Delete(ColumnPredicate where) => new MigrationBuilder(PostgresProviderFor()).DeleteDataWhere("dop_rows", where).Nodes[0];

    

    private static void Expect((long[] Changed, int? Rows) actual, int rows, params long[] changed)
    {
        Assert.Equal(changed, actual.Changed);
        Assert.Equal(rows, actual.Rows);
    }

    // One op in its own unit: the ids that changed, and the rows the engine reported for it.
    private static async Task<(long[] Changed, int? Rows)> RunAsync(DataOpDb db, Node op, string verb)
    {
        var before = await db.SnapshotAsync("dop_rows", Columns);
        var seen = db.Ops(verb).Count;
        await db.ApplyAsync(op);
        var after = await db.SnapshotAsync("dop_rows", Columns);
        var events = db.Ops(verb);
        Assert.Equal(seen + 1, events.Count);
        Assert.Null(events[^1].Error);
        return (DataOpDb.Changed(before, after), events[^1].RowsAffected);
    }

    [SkippableTheory(DisplayName = "ORML-284 AC1 UpdateData changes exactly the rows its predicate is true for, reads the pre-update row on the right, and reports the rows matched")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Update_changes_the_matched_rows(string engine)
    {
        await using var db = await SeedAsync(engine);

        Expect(await RunAsync(db, Update([Set("rank", I(100))], ColumnPredicate.Equal(C("name"), T("x"))), "UPDATE"), 3, 1L, 2L, 6L);
        Assert.Equal(Ids(1L, 2L, 6L), await db.IdsAsync("dop_rows", ColumnPredicate.Equal(C("rank"), I(100))));

        // A statement that matches no row is a successful no-op.
        Expect(await RunAsync(db, Update([Set("rank", I(1))], IdIs(999)), "UPDATE"), 0);

        // A NULL operand is not true: the row with no rank is left alone.
        Expect(await RunAsync(db, Update([Set("note", T("lt"))], ColumnPredicate.Less(C("rank"), I(10))), "UPDATE"), 1, 3L);

        // NOT of an unknown stays unknown: the row with no name is neither x nor not x.
        Expect(await RunAsync(db, Update([Set("note", T("nx"))], ColumnPredicate.Not(ColumnPredicate.Equal(C("name"), T("x")))), "UPDATE"), 2, 4L, 5L);

        // The right-hand sides read the row as it was: two columns swap.
        Expect(await RunAsync(db, Update([Set("a", C("b")), Set("b", C("a"))], IdIs(1)), "UPDATE"), 1, 1L);
        Assert.Equal("x|100|10|1|~", (await db.SnapshotAsync("dop_rows", Columns))[1]);

        // A SET that changes nothing still reports the rows it matched.
        Expect(await RunAsync(db, Update([Set("rank", C("rank"))], ColumnPredicate.Equal(C("name"), T("x"))), "UPDATE"), 3);

        // The null literal assigns NULL.
        await RunAsync(db, Update([Set("note", ColumnValue.NullLiteral())], IdIs(2)), "UPDATE");
        Assert.Equal(Ids(1, 2), await db.IdsAsync("dop_rows", ColumnPredicate.IsNull(C("note"))));

        // The explicit Always touches every row.
        Expect(await RunAsync(db, Update([Set("note", T("all"))], ColumnPredicate.Always()), "UPDATE"), 6, 1L, 2L, 3L, 4L, 5L, 6L);
    }

    [SkippableTheory(DisplayName = "ORML-284 AC2 DeleteData with a predicate deletes exactly the rows its predicate is true for and reports the rows matched; Always deletes every row")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Delete_removes_the_matched_rows(string engine)
    {
        await using var db = await SeedAsync(engine);

        Expect(await RunAsync(db, Delete(IdIs(999)), "DELETE"), 0);

        // A NULL operand is not true: rank 5 and 7 and 15 and 20 are not above 10 except 15 and 20; the NULL ranks stay.
        Expect(await RunAsync(db, Delete(ColumnPredicate.Greater(C("rank"), I(10))), "DELETE"), 2, 2L, 5L);

        Expect(await RunAsync(db, Delete(ColumnPredicate.IsNull(C("rank"))), "DELETE"), 2, 4L, 6L);
        Assert.Equal(2, await db.CountAsync("dop_rows"));

        Expect(await RunAsync(db, Delete(ColumnPredicate.Always()), "DELETE"), 2, 1L, 3L);
        Assert.Equal(0, await db.CountAsync("dop_rows"));
    }

    [SkippableTheory(DisplayName = "ORML-284 AC2 the existing IN-list DeleteData still deletes by column and values and is reported as before")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task The_in_list_delete_is_unchanged(string engine)
    {
        await using var db = await SeedAsync(engine);

        await db.ApplyAsync(b => b.DeleteData("dop_rows", "name", "x", "z"));

        Assert.Equal(Ids(3, 4), (await db.SnapshotAsync("dop_rows", Columns)).Keys.ToArray());
        Assert.Equal(4, Assert.Single(db.Ops("DELETE")).RowsAffected);
    }

    [SkippableTheory(DisplayName = "ORML-284 AC8 each op is one Ddl statement event with its rendered text and its row count, inside the transaction of its unit")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task One_event_per_op(string engine)
    {
        await using var db = await SeedAsync(engine);
        var before = db.Sink.Statements.Count;

        await db.ApplyAsync(b => b
            .UpdateData("dop_rows", [Set("rank", I(1))], ColumnPredicate.Equal(C("name"), T("x")))
            .DeleteDataWhere("dop_rows", ColumnPredicate.IsNull(C("name"))));

        var events = db.Sink.Statements.Skip(before).Where(s => s.Kind == StatementKind.Ddl).ToList();
        var update = Assert.Single(events, e => e.Text.StartsWith("UPDATE ", StringComparison.Ordinal));
        var delete = Assert.Single(events, e => e.Text.StartsWith("DELETE ", StringComparison.Ordinal));
        Assert.Equal("UPDATE \"dop_rows\" SET \"rank\" = 1 WHERE \"name\" = 'x'", update.Text);
        Assert.Equal("DELETE FROM \"dop_rows\" WHERE \"name\" IS NULL", delete.Text);
        Assert.Equal(3, update.RowsAffected);
        Assert.Equal(1, delete.RowsAffected);
        Assert.NotNull(update.TransactionId);
        Assert.Equal(update.TransactionId, delete.TransactionId);
        Assert.DoesNotContain(db.Sink.Statements, s => s.Kind == StatementKind.Maintenance);
    }
}
