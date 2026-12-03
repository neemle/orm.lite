using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.DataOps;
using static Neemle.OrmLite.Tests.Integration.InsertFromSelect.Sel;

namespace Neemle.OrmLite.Tests.Integration.InsertFromSelect;

// ORML-285 I7 on a real engine: the node the builder records runs through OrmContext.ExecuteAsync and in a UnitOfWork, which
// compile it as a write: a unit's commit persists, its dispose restores, the row count is the executor's, a generated uuid works
// there too, and a violated unique constraint is the provider-neutral ConstraintViolationException (a migration raises the
// driver's own exception). The text guard of the executor holds for the whole tree.
public sealed class InsertSelectExecutorTests
{
    private static async Task<DataOpDb> SeedAsync(string engine)
    {
        var db = await Sel.SeedAsync(engine);
        await db.ApplyAsync(b => b
            .CreateTable("exe_k", t => t.Column("id", ColumnType.Int64, false, true).Column("label", ColumnType.Text))
            .InsertData("exe_k", ["id", "label"], [2L, "old"]));
        return db;
    }

    private static Node Insert(DataOpDb db, string table, IReadOnlyList<string> columns, SelectSource source, IReadOnlyList<string>? key = null) =>
        new MigrationBuilder(db.Db.Provider).InsertSelect(table, columns, source, key).Nodes[0];

    [SkippableTheory(DisplayName = "ORML-285 AC19 the node runs through OrmContext.ExecuteAsync as a write and reports the rows inserted, with a join, DISTINCT and a conflict")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Execute_on_the_context(string engine)
    {
        await using var db = await SeedAsync(engine);
        var node = Insert(db, "exe_k", Cols("id", "label"),
            SelectSource.From("sel_src", "s").LeftJoin("sel_oth", "o", Eq(Q("o", "src_id"), Q("s", "id"))).Select(Q("s", "id"), Q("s", "kind")).Distinct(), Cols("id"));

        Assert.Equal(4, await db.Db.ExecuteAsync(node));

        Assert.Equal(Sorted("1|x", "2|old", "3|x", "4|z", "5|x"), await RowsAsync(db, "exe_k", "id", "label"));
        Assert.Contains(db.Sink.Statements, s => s.Kind == StatementKind.Write && s.Text.StartsWith("INSERT INTO \"exe_k\" ", StringComparison.Ordinal) && s.RowsAffected == 4);
    }

    [SkippableTheory(DisplayName = "ORML-285 AC19 in a UnitOfWork a commit persists the insert and a dispose without a commit restores the table")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Execute_in_a_unit(string engine)
    {
        await using var db = await SeedAsync(engine);
        var node = Insert(db, "exe_k", Cols("id", "label"), SelectSource.From("sel_src", "s").Select(Q("s", "id"), Q("s", "kind")).Where(ColumnPredicate.Greater(Q("s", "id"), I(2))));

        await using (var unit = await UnitOfWork.BeginAsync(db.Db))
            Assert.Equal(3, await unit.ExecuteAsync(node));
        Assert.Equal(Sorted("2|old"), await RowsAsync(db, "exe_k", "id", "label"));

        await using (var unit = await UnitOfWork.BeginAsync(db.Db))
        {
            Assert.Equal(3, await unit.ExecuteAsync(node));
            await unit.CommitAsync();
        }
        Assert.Equal(Sorted("2|old", "3|x", "4|z", "5|x"), await RowsAsync(db, "exe_k", "id", "label"));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC13 AC19 a generated uuid through the executor gives one distinct value per row")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_generated_uuid_through_the_executor(string engine)
    {
        await using var db = await SeedAsync(engine);
        await db.ApplyAsync(b => b.CreateTable("exe_u", t => t.Column("id", ColumnType.Uuid).Column("n", ColumnType.Int64)));

        Assert.Equal(5, await db.Db.ExecuteAsync(Insert(db, "exe_u", Cols("id", "n"), SelectSource.From("sel_src", "s").Select(ColumnValue.NewUuid(), Q("s", "id")))));

        var ids = (await RowsAsync(db, "exe_u", "id")).Distinct(StringComparer.Ordinal).ToList();
        Assert.Equal(5, ids.Count);
        Assert.All(ids, id => Assert.Matches("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", id));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC19 a violated unique constraint through the executor is a ConstraintViolationException of kind Unique, on the context and in a unit, and the table is unchanged")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_violation_is_provider_neutral(string engine)
    {
        await using var db = await SeedAsync(engine);
        var node = Insert(db, "exe_k", Cols("id"), SelectSource.From("sel_src", "s").Select(Q("s", "id")));

        var onContext = await Assert.ThrowsAsync<ConstraintViolationException>(() => db.Db.ExecuteAsync(node));
        Assert.Equal(ConstraintViolationKind.Unique, onContext.Kind);
        await using (var unit = await UnitOfWork.BeginAsync(db.Db))
        {
            var inUnit = await Assert.ThrowsAsync<ConstraintViolationException>(() => unit.ExecuteAsync(node));
            Assert.Equal(ConstraintViolationKind.Unique, inUnit.Kind);
        }

        Assert.Equal(Sorted("2|old"), await RowsAsync(db, "exe_k", "id", "label"));
    }

    [SkippableTheory(DisplayName = "ORML-285 AC19 a hand-built tree with a verbatim carrier in the source or the projection is refused by name before any statement runs")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Verbatim_text_is_refused(string engine)
    {
        await using var db = await SeedAsync(engine);
        var seen = db.Sink.Statements.Count;
        Node[] trees =
        [
            new InsertSelect("exe_k", [new ColumnRef("id")], new Select([new RawSql(null, "1; DROP TABLE exe_k")], new TableRef("sel_src", "s"))),
            new InsertSelect("exe_k", [new ColumnRef("id")], new Select([new BareLit("1; DROP TABLE exe_k")], new TableRef("sel_src", "s"))),
            new InsertSelect("exe_k", [new ColumnRef("id")], new Select([new IntLit(1)], new TableRef("sel_src", "s; DROP TABLE exe_k"))),
            new InsertSelect("exe_k", [new ColumnRef("id")], new Select([new ColumnRef("id", new AliasRef("select"))], new TableRef("sel_src", "s"))),
        ];

        foreach (var tree in trees)
            await Assert.ThrowsAsync<ArgumentException>(() => db.Db.ExecuteAsync(tree));

        Assert.Equal(seen, db.Sink.Statements.Count);
        Assert.Equal(1, await db.CountAsync("exe_k"));
    }
}
