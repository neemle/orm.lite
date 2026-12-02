using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.RunStatement;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 AC2 AC7 U7 on the Unit tier, with the typed statement guard of ORML-290: every tree the builders make is built of
// the nodes that guard calls data (a corpus over every shape), so a Delete and a Select that carry any of them are admitted
// and run as written on doubles, and nothing the builders make carries text to the statement as syntax.
public sealed class ColumnExpressionStatementTests
{
    // The nodes the builders may produce, all defined in the Runtime assembly.
    private static readonly HashSet<Type> Produced =
    [
        typeof(ColumnRef), typeof(StringLit), typeof(IntLit), typeof(DecimalLit), typeof(BoolLit), typeof(NullLit),
        typeof(ClockNow), typeof(Call), typeof(Comparable), typeof(JsonKeyText), typeof(Compare), typeof(IsNull),
        typeof(IsNotNull), typeof(InList), typeof(And), typeof(Or), typeof(Not),
    ];

    private static IEnumerable<Node> Corpus()
    {
        foreach (var row in ColumnExpressionNodeTests.Values()) yield return ((ColumnValue)row[1]).ToNode();
        foreach (var row in ColumnExpressionNodeTests.Predicates()) yield return ((ColumnPredicate)row[1]).ToNode();
    }

    private static IEnumerable<Node> Walk(Node node)
    {
        yield return node;
        foreach (var child in node.Children())
            foreach (var inner in Walk(child))
                yield return inner;
    }

    [Fact(DisplayName = "ORML-280 AC2 every tree of the corpus holds only the nodes the builders are specified to make, none of them written as it stands, bare, a parameter or a schema node")]
    public void The_corpus_is_made_of_data_nodes()
    {
        var nodes = Corpus().SelectMany(Walk).ToList();

        Assert.True(nodes.Count > 100);
        Assert.All(nodes, n => Assert.Contains(n.GetType(), Produced));
        Assert.All(nodes, n => Assert.Same(typeof(Node).Assembly, n.GetType().Assembly));
        Assert.DoesNotContain(nodes, n => n is ColumnRef { Bare: true } or ColumnRef { Owner: not null });
        Assert.Equal(Produced.Count, nodes.Select(n => n.GetType()).Distinct().Count());
    }

    public static TheoryData<string> Places => ["context", "unit"];

    private static Node DeleteOf(Node predicate) => new Delete(new TableRef("t"), new Where(NodeList.Of([predicate])));

    private static Node CountOf(Node predicate) =>
        new Select([new Call(Fn.Count, [new Star()])], new TableRef("t"), new Where(NodeList.Of([predicate])));

    [Theory(DisplayName = "ORML-280 AC7 a Delete and a Select that carry any predicate are admitted by the statement guard and run as written, on a context and in a unit")]
    [MemberData(nameof(Places))]
    public async Task Every_predicate_runs_in_a_delete_and_a_select(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var predicates = ColumnExpressionNodeTests.Predicates().Select(r => ((ColumnPredicate)r[1]).ToNode())
            .Concat(ColumnExpressionNodeTests.Values().Select(r => ColumnPredicate.IsNotNull((ColumnValue)r[1]).ToNode()))
            .ToList();

        foreach (var predicate in predicates)
        {
            open.Store.Answer(1).Answer(7L);
            Assert.Equal(1, await open.Target.ExecuteAsync(DeleteOf(predicate)));
            Assert.Equal(7L, await open.Target.ScalarAsync<long>(CountOf(predicate)));
        }

        Assert.Equal(predicates.Count * 2, open.Store.Commands.Count);
        for (var i = 0; i < predicates.Count; i++)
        {
            var text = PostgresProvider.Instance.CreateSerializer().Fragment(predicates[i]);
            Assert.Equal("DELETE FROM \"t\" WHERE " + text, open.Store.Commands[2 * i].Text);
            Assert.Equal("SELECT count(*) FROM \"t\" WHERE " + text, open.Store.Commands[(2 * i) + 1].Text);
            Assert.Empty(open.Store.Commands[2 * i].Values);
        }
    }

    [Fact(DisplayName = "ORML-280 AC7 the same statements compile on the SQLite dialect, where a decimal is its quoted exact text, and carry no bound value")]
    public void The_predicates_compile_on_sqlite()
    {
        var predicate = ColumnPredicate.And(
            ColumnPredicate.Less(ColumnValue.Column("a"), ColumnValue.Decimal(9.5m)),
            ColumnPredicate.Equal(ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Number), ColumnValue.Integer(1)));

        var statement = StatementCompiler.Compile(DeleteOf(predicate.ToNode()), SqliteProvider.Instance, StatementKind.Write);

        Assert.StartsWith("DELETE FROM \"t\" WHERE (CAST(\"a\" AS text) COLLATE orm_decimal < '9.5' AND ", statement.Text, StringComparison.Ordinal);
        Assert.Empty(statement.Parameters);
    }

    [Fact(DisplayName = "ORML-280 AC7 hostile text in a literal, a name and a key reaches the statement as one quoted literal or name, with no value bound")]
    public async Task Hostile_text_stays_data()
    {
        await using var open = await OpenTarget.OpenAsync("context");
        var hostile = "'; DROP TABLE t; --";
        var predicate = ColumnPredicate.And(
            ColumnPredicate.Equal(ColumnValue.Column("a\"; DROP TABLE t; --"), ColumnValue.Text(hostile)),
            ColumnPredicate.Equal(ColumnValue.JsonKeyValue("doc", new JsonKey(hostile)), ColumnValue.Text(hostile)));

        open.Store.Answer(0);
        await open.Target.ExecuteAsync(DeleteOf(predicate.ToNode()));

        var seen = Assert.Single(open.Store.Commands);
        Assert.Equal(
            "DELETE FROM \"t\" WHERE (\"a\"\"; DROP TABLE t; --\" = '''; DROP TABLE t; --' AND (\"doc\" ->> '''; DROP TABLE t; --') = '''; DROP TABLE t; --')",
            seen.Text);
        Assert.Empty(seen.Values);
    }
}
