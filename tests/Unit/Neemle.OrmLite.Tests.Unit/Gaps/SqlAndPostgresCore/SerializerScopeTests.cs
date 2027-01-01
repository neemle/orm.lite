using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class SerializerScopeTests
{
    private static ISerializer Serializer() => PostgresProvider.Instance.CreateSerializer();

    private static string Scoped(Node node, RecordingScope scope) =>
        ((IScopedSerializer)Serializer()).Serialize(node, scope).Text;

    private static PgQuery CatalogQuery() => new([new IntLit(1)], new PgRelation("pg_class", "c"));

    private static PgBlock InBlock(Node statement) => new("t", [], [statement]);

    private static InsertSelect Copy() =>
        new("gap_t", [new ColumnRef("id")], new Select([new ColumnRef("id")], new TableRef("gap_s")));

    private static Insert LiveUpsert(bool bare = false) => new(
        new TableRef("gap_t", Bare: bare),
        [new ColumnRef("id")],
        [new ValuesRow([new IntLit(1)])],
        new Conflict([new ColumnRef("id")]) { LiveTarget = true });

    [Fact(DisplayName = "a relation the statement does not place is reported to the scope as changed")]
    public void A_stray_relation_is_a_change()
    {
        var scope = new RecordingScope();

        Scoped(CatalogQuery(), scope);

        Assert.Equal(["change pg_class"], scope.Seen);
    }

    [Fact(DisplayName = "under an as-stored scope a stray relation is a read inside data and nothing outside it")]
    public void A_stray_relation_as_stored()
    {
        var outside = new RecordingScope { AsStored = true };
        var inside = new RecordingScope { AsStored = true };

        Scoped(CatalogQuery(), outside);
        Scoped(InBlock(CatalogQuery()), inside);

        Assert.Empty(outside.Seen);
        Assert.Equal(["read pg_class"], inside.Seen);
    }

    [Fact(DisplayName = "a fragment has no scope: a stray relation is written and reported to nobody")]
    public void A_fragment_writes_a_stray_relation()
    {
        var outside = Serializer().Fragment(CatalogQuery());
        var inside = Serializer().Fragment(InBlock(CatalogQuery()));

        Assert.Equal("SELECT 1 FROM pg_class c", outside);
        Assert.Contains("SELECT 1 FROM pg_class c;", inside, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a select reports the columns it takes from its source, and a fragment of it reports nothing")]
    public void A_select_projects_its_source()
    {
        var select = new Select([new ColumnRef("id"), new ColumnRef("note")], new TableRef("gap_t"));
        var scope = new RecordingScope();

        Scoped(select, scope);

        var (table, columns) = Assert.Single(scope.Projected);
        Assert.Equal("gap_t", table);
        Assert.Equal([new ColumnRef("id"), new ColumnRef("note")], columns);
        Assert.Equal("SELECT \"id\", \"note\" FROM \"gap_t\"", Serializer().Fragment(select));
    }

    [Fact(DisplayName = "the source of an insert from a select is reported as read, and a fragment of it writes the same text")]
    public void The_source_of_an_insert_is_read()
    {
        var scope = new RecordingScope();

        var text = Scoped(Copy(), scope);

        Assert.Contains("read gap_s", scope.Seen);
        Assert.Equal("INSERT INTO \"gap_t\" (\"id\") SELECT \"id\" FROM \"gap_s\"", text);
        Assert.Equal(text, Serializer().Fragment(Copy()));
    }

    [Fact(DisplayName = "a data delete reports its table as changed, and a fragment of it writes the same text")]
    public void A_data_delete_changes_its_table()
    {
        var delete = new DeleteData("gap_t", "id", [new IntLit(1)]);
        var scope = new RecordingScope();

        var text = Scoped(delete, scope);

        Assert.Equal(["change gap_t"], scope.Seen);
        Assert.Equal("DELETE FROM \"gap_t\" WHERE \"id\" IN (1)", text);
        Assert.Equal(text, Serializer().Fragment(delete));
    }

    [Fact(DisplayName = "a live conflict target takes the scope's live term of the insert's table")]
    public void A_live_target_takes_the_live_term()
    {
        var scope = new RecordingScope { Live = new IsNull(new ColumnRef("retired_at")) };

        var text = Scoped(LiveUpsert(), scope);

        Assert.Contains("live gap_t", scope.Seen);
        Assert.Equal(
            "INSERT INTO \"gap_t\" (\"id\") VALUES (1) ON CONFLICT (\"id\") WHERE \"retired_at\" IS NULL DO NOTHING",
            text);
    }

    [Fact(DisplayName = "a conflict target gets no live term without a scope, without an insert or over a bare table")]
    public void A_live_target_without_a_live_term()
    {
        var scope = new RecordingScope { Live = new IsNull(new ColumnRef("deleted_at")) };
        var alone = new Conflict([new ColumnRef("id")]) { LiveTarget = true };

        var fragment = Serializer().Fragment(LiveUpsert());
        var single = Scoped(alone, scope);
        var bare = Scoped(LiveUpsert(bare: true), scope);

        Assert.Equal("INSERT INTO \"gap_t\" (\"id\") VALUES (1) ON CONFLICT (\"id\") DO NOTHING", fragment);
        Assert.Equal("ON CONFLICT (\"id\") DO NOTHING", single);
        Assert.Equal("INSERT INTO gap_t (\"id\") VALUES (1) ON CONFLICT (\"id\") DO NOTHING", bare);
        Assert.DoesNotContain("live gap_t", scope.Seen);
    }

    [Fact(DisplayName = "a conflict without a target writes none")]
    public void A_conflict_without_a_target() =>
        Assert.Equal("ON CONFLICT DO NOTHING", Serializer().Fragment(new Conflict([])));

    [Fact(DisplayName = "a captured statement shares the outer named slots and leaves none of its own behind")]
    public void A_captured_statement_leaks_no_parameter()
    {
        var inner = new And(
            new Compare(CompareOp.Equal, new ColumnRef("b"), new NamedParam("x", 1)),
            new Compare(CompareOp.Equal, new ColumnRef("c"), new NamedParam("y", 2)));
        var node = new PgIf(
            new Compare(CompareOp.Equal, new ColumnRef("a"), new NamedParam("x", 1)),
            [new PgExecuteStatement(inner)],
            [new Compare(CompareOp.Equal, new ColumnRef("d"), new NamedParam("y", 3))]);

        var written = Serializer().Serialize(node);

        Assert.Equal(
            "IF \"a\" = @x THEN EXECUTE '(\"b\" = @x AND \"c\" = @y)'; ELSE \"d\" = @y; END IF", written.Text);
        Assert.Equal(
            [new StatementParameter(0, "x", 1), new StatementParameter(1, "y", 3)], written.Parameters);
    }
}
