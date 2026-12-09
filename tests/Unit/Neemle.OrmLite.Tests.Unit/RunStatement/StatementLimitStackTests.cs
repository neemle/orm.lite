using System.Runtime.ExceptionServices;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// ORML-377 AC5: a tree at the depth limit compiles for both providers on a thread with a 1 MB stack. Each shape is a
// different recursive path through the shape guard, the capability walk and a serializer; the serializer arms with the
// largest frames or the most frames per level are the ones picked. An overflow ends the test host, which is the failure.
public sealed class StatementLimitStackTests
{
    private const int StackBytes = 1024 * 1024;

    private static readonly Dictionary<string, Func<(Node Tree, StatementKind Kind)>> Shapes = new(StringComparer.Ordinal)
    {
        ["and"] = () => Write(StatementLimitTrees.AndChain(Max - 2)),
        ["not"] = () => (StatementLimitTrees.DeleteDeep(Max), StatementKind.Write),
        ["table-check"] = () => (StatementLimitTrees.TableDeep(Max), StatementKind.Write),
        ["subquery"] = Subqueries,
        ["exists"] = Exists,
        ["call-decimal"] = () => Write(StatementLimitTrees.Wrapped(
            new IntLit(1), Max - 3, n => new Call(Fn.Coalesce, [n, new DecimalLit(1.5m)]))),
        ["compare-decimal"] = () => Write(StatementLimitTrees.Wrapped(
            new IntLit(1), Max - 3, n => new Compare(CompareOp.Equal, n, new DecimalLit(1.5m)))),
        ["case"] = () => Write(StatementLimitTrees.Wrapped(
            new BoolLit(true), Max - 3, n => new CaseWhen(n, new IntLit(1), new IntLit(2)))),
        ["json-helpers"] = JsonHelpers,
    };

    private static int Max => StatementLimitTrees.MaxDepth;

    public static TheoryData<string, string> Cases()
    {
        var cases = new TheoryData<string, string>();
        foreach (var shape in Shapes.Keys)
        {
            cases.Add(shape, "sqlite");
            cases.Add(shape, "postgres");
        }
        return cases;
    }

    [Theory(DisplayName = "ORML-377 AC5 a tree of depth 1000 compiles on a 1 MB stack")]
    [MemberData(nameof(Cases))]
    public void A_tree_at_the_depth_limit_compiles_on_a_small_stack(string shape, string engine)
    {
        ISqlProvider provider = engine == "sqlite" ? SqliteProvider.Instance : PostgresProvider.Instance;
        var (tree, kind) = Shapes[shape]();
        Assert.Equal(Max, StatementLimitTrees.Depth(tree));

        var length = OnSmallStack(() => StatementCompiler.Compile(tree, provider, kind).Text.Length);

        Assert.True(length > Max, "the compiled text holds a level per node of the chain");
    }

    private static (Node, StatementKind) Write(Node term) => (StatementLimitTrees.DeleteOf(term), StatementKind.Write);

    // Select, ScalarSubquery, Select, ...: two levels a step, from the two of the innermost Select.
    private static (Node, StatementKind) Subqueries()
    {
        var query = new Select([new IntLit(1)]);
        for (var i = 0; i < (Max - 2) / 2; i++) query = new Select([new ScalarSubquery(query)]);
        return (query, StatementKind.Read);
    }

    // Select, Where, Exists, Select, ...: three levels a step, the remainder made up under the innermost Where.
    private static (Node, StatementKind) Exists()
    {
        const int steps = 330;
        var query = new Select(
            [new IntLit(1)], Where: new Where([StatementLimitTrees.Term(Max - (steps * 3) - 2, new BoolLit(true))]));
        for (var i = 0; i < steps; i++)
            query = new Select([new IntLit(1)], Where: new Where([new Exists(query)]));
        return (query, StatementKind.Read);
    }

    // The JSON helper arms that write a child once, nested to the limit, with the arms that write a child several times
    // at the bottom, where their weight multiplies a handful of nodes only.
    private static (Node, StatementKind) JsonHelpers()
    {
        Node document = new ColumnRef("doc");
        var key = new StringLit("k");
        Node bottom = new CustomFieldRead(
            new JsonArrayContainsString(new CustomFieldRead(document, "a", CustomFieldKind.Instant), key, key),
            "b", CustomFieldKind.Text);
        bottom = new Comparable(new MovedNumberOrEpochMillis(bottom, key, new ClockNow()), JsonValueOrder.Number);
        bottom = new JsonArrayContainsAny(bottom, key, [new StringLit("v")]);

        var step = 0;
        var levels = Max - 2 - StatementLimitTrees.Depth(bottom);
        var term = StatementLimitTrees.Wrapped(bottom, levels, n => (step++ % 7) switch
        {
            0 => new JsonKeyText(n, key),
            1 => new JsonDocumentOrEmpty(n),
            2 => new JsonConcat(n, document),
            3 => new JsonRemoveKey(n, key),
            4 => new JsonObjectOf(key, n),
            5 => new JsonIntOrZero(n),
            _ => new Call(Fn.Length, [n]),
        });
        return Write(term);
    }

    private static T OnSmallStack<T>(Func<T> work)
    {
        T? result = default;
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try { result = work(); }
                catch (Exception e) { failure = e; }
            },
            StackBytes);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return result!;
    }
}
