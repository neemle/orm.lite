using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class StandardSerializerSpellingTests
{
    private static SerializedStatement Written(Node node) => PostgresProvider.Instance.CreateSerializer().Serialize(node);

    private static string Refused(Node node) => Assert.Throws<NotSupportedException>(() => Written(node)).Message;

    private static Select Ids() => new([new ColumnRef("id")], new TableRef("gap_s"));

    [Theory(DisplayName = "each column type the standard serializer spells has its own name")]
    [InlineData(ColumnType.Text, 0, 0, "text")]
    [InlineData(ColumnType.Int32, 0, 0, "integer")]
    [InlineData(ColumnType.Int64, 0, 0, "bigint")]
    [InlineData(ColumnType.Bool, 0, 0, "boolean")]
    [InlineData(ColumnType.Double, 0, 0, "double precision")]
    [InlineData(ColumnType.Date, 0, 0, "date")]
    [InlineData(ColumnType.Decimal, 10, 2, "numeric(10, 2)")]
    [InlineData(ColumnType.Decimal, 0, 0, "numeric")]
    public void Column_types_are_spelled(ColumnType kind, int precision, int scale, string text) =>
        Assert.Equal(text, Written(new TypeRef(kind, precision, scale)).Text);

    [Fact(DisplayName = "a value outside a closed set is refused, never written as another one")]
    public void Unknown_values_are_refused()
    {
        var column = new ColumnRef("a");

        Assert.Equal("PostgresSerializer has no spelling for the column type 99.", Refused(new TypeRef((ColumnType)99)));
        Assert.Equal("no spelling for 99.", Refused(new Call((Fn)99, [column])));
        Assert.Equal("no spelling for 99.", Refused(new Compare((CompareOp)99, column, new IntLit(1))));
        Assert.Equal("no spelling for 99.", Refused(new Aggregate((AggregateFn)99, column)));
    }

    [Theory(DisplayName = "each referential action of a foreign key has its own clause, on update before on delete")]
    [InlineData(ReferentialAction.NoAction, ReferentialAction.Cascade, "ON UPDATE NO ACTION ON DELETE CASCADE")]
    [InlineData(ReferentialAction.Restrict, ReferentialAction.SetNull, "ON UPDATE RESTRICT ON DELETE SET NULL")]
    [InlineData(ReferentialAction.Cascade, ReferentialAction.NoAction, "ON UPDATE CASCADE ON DELETE NO ACTION")]
    [InlineData(ReferentialAction.SetNull, ReferentialAction.Restrict, "ON UPDATE SET NULL ON DELETE RESTRICT")]
    public void Referential_actions_are_spelled(ReferentialAction update, ReferentialAction delete, string clause)
    {
        var key = new AddForeignKey(
            "fk", "gap_c", [new ColumnRef("pid")], "gap_p", [new ColumnRef("id")], delete, update);

        Assert.EndsWith(clause, Written(key).Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a referential action outside the set is refused")]
    public void An_unknown_referential_action_is_refused()
    {
        var key = new AddForeignKey(
            "fk", "gap_c", [new ColumnRef("pid")], "gap_p", [new ColumnRef("id")], (ReferentialAction)99);

        Assert.Equal("PostgresSerializer has no spelling for the referential action 99.", Refused(key));
    }

    [Fact(DisplayName = "an operation that only a provider can lower is refused by its name when written unlowered")]
    public void Unlowered_operations_are_refused()
    {
        Node[] operations =
        [
            new ConvertForeignKeyAction(
                "gap_c", "fk", [new ColumnRef("pid")], "gap_p", [new ColumnRef("id")],
                ReferentialAction.Cascade, ReferentialAction.Restrict, ReferentialAction.NoAction),
            new ConvertToLiveOnlyIndex(
                "gap_t", [new ColumnRef("a")], "deleted_at", "ux_total", "ux_live", false, "1", false),
            new ReconcileIndex(new CreateIndex("ix", "gap_t", [new ColumnRef("a")]), [new ColumnRef("a")]),
            new Script([]),
        ];

        Assert.All(operations, operation => Assert.Equal(
            $"{operation.Name} reaches PostgresSerializer only after the provider has lowered it; compile it with DdlCompiler.",
            Refused(operation)));
    }

    [Fact(DisplayName = "a provider without a session lock refuses one by its serializer's name")]
    public void A_session_lock_without_a_spelling_is_refused()
    {
        var serializer = SqliteProvider.Instance.CreateSerializer();

        var refusal = Assert.Throws<NotSupportedException>(
            () => serializer.Serialize(new SessionLock(SessionLockOp.Wait, new IntLit(1))));

        Assert.Equal("SqliteSerializer has no spelling for a session lock.", refusal.Message);
    }

    [Fact(DisplayName = "a trash listing shows at most the first 200 characters of the label column, as text")]
    public void A_trash_label_is_cut()
    {
        var branch = new SoftTrashBranch(
            "Doc", "gap_docs", "id", "name", "deleted_at", null,
            new Where([new IsNotNull(new ColumnRef("deleted_at"))]));

        var text = SqliteProvider.Instance.CreateSerializer().Serialize(branch).Text;

        Assert.Contains("substr(CAST(\"name\" AS text), 1, 200) AS label", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an existence test and its negation differ by NOT")]
    public void Exists_and_not_exists()
    {
        Assert.Equal("EXISTS (SELECT \"id\" FROM \"gap_s\")", Written(new Exists(Ids())).Text);
        Assert.Equal("NOT EXISTS (SELECT \"id\" FROM \"gap_s\")", Written(new Exists(Ids(), true)).Text);
    }

    [Fact(DisplayName = "an insert of seed rows writes them in order, and one of no rows writes none")]
    public void Seed_rows_are_written()
    {
        var empty = new InsertData("gap_t", [new ColumnRef("id")], []);
        var two = new InsertData(
            "gap_t", [new ColumnRef("id")], [new ValuesRow([new IntLit(1)]), new ValuesRow([new IntLit(2)])]);

        Assert.Equal("INSERT INTO \"gap_t\" (\"id\") VALUES ", Written(empty).Text);
        Assert.Equal("INSERT INTO \"gap_t\" (\"id\") VALUES (1), (2)", Written(two).Text);
    }

    [Fact(DisplayName = "distinct named parameters take the next slot each and a repeated name takes its first one")]
    public void Named_parameters_keep_their_slots()
    {
        var node = new And(
            new Compare(CompareOp.Equal, new ColumnRef("a"), new NamedParam("x", 1)),
            new And(
                new Compare(CompareOp.Equal, new ColumnRef("b"), new NamedParam("y", 2)),
                new Compare(CompareOp.Equal, new ColumnRef("c"), new NamedParam("x", 1))));

        var written = Written(node);

        Assert.Equal("(\"a\" = @x AND (\"b\" = @y AND \"c\" = @x))", written.Text);
        Assert.Equal([new StatementParameter(0, "x", 1), new StatementParameter(1, "y", 2)], written.Parameters);
    }

    [Fact(DisplayName = "a view definition holds the values of its parameters, not placeholders")]
    public void A_view_inlines_its_parameters()
    {
        var view = new CreateView("gap_v", new Select(
            [new ColumnRef("id")],
            new TableRef("gap_t"),
            new Where([new Compare(CompareOp.Equal, new ColumnRef("a"), new NamedParam("x", 1))])));

        var written = Written(view);

        Assert.Empty(written.Parameters);
        Assert.EndsWith("WHERE \"a\" = 1", written.Text, StringComparison.Ordinal);
    }
}
