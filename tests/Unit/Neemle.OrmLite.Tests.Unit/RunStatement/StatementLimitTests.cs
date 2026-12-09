using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// ORML-377: a statement tree over the depth or the node bound is refused by name before any recursive pass reads it, and a
// tree within the bounds is untouched. The rows that would hang or end the test host without the bound are not here
// (StatementLimitStressTests), so this class can be run against a broken bound. Every row builds its tree inside the test.
public sealed class StatementLimitTests
{
    private const int Max = StatementLimitTrees.MaxDepth;
    private const int Nodes = StatementLimitTrees.MaxNodes;
    private const string TooDeep = "deeper than 1000 levels";
    private const string TooMany = "more than 1000000 nodes";

    private static ISqlProvider Postgres => PostgresProvider.Instance;

    public static TheoryData<string> Places => ["context", "unit"];

    public static TheoryData<string> Entries => ["data", "schema", "required"];

    [Theory(DisplayName = "ORML-377 AC1 AC3 a tree of depth 1000 is accepted")]
    [MemberData(nameof(Entries))]
    public void A_tree_at_the_depth_limit_is_accepted(string entry)
    {
        var tree = Deep(entry, Max);
        Assert.Equal(Max, StatementLimitTrees.Depth(tree));

        Enter(entry, tree);
    }

    [Theory(DisplayName = "ORML-377 AC1 AC3 a tree of depth 1001 is refused, naming the limit and the parameter")]
    [MemberData(nameof(Entries))]
    public void A_tree_over_the_depth_limit_is_refused(string entry)
    {
        var tree = Deep(entry, Max + 1);
        Assert.Equal(Max + 1, StatementLimitTrees.Depth(tree));

        Refused(TooDeep, "tree", () => Enter(entry, tree));
    }

    [Theory(DisplayName = "ORML-377 AC2 AC3 a tree of 1000000 nodes is accepted")]
    [MemberData(nameof(Entries))]
    public void A_tree_at_the_node_limit_is_accepted(string entry)
    {
        var tree = Wide(entry, Nodes);
        Assert.Equal(Nodes, Count(tree));

        Enter(entry, tree);
    }

    [Theory(DisplayName = "ORML-377 AC2 AC3 a tree of 1000001 nodes is refused, naming the limit and the parameter")]
    [MemberData(nameof(Entries))]
    public void A_tree_over_the_node_limit_is_refused(string entry)
    {
        var tree = Wide(entry, Nodes + 1);
        Assert.Equal(Nodes + 1, Count(tree));

        Refused(TooMany, "tree", () => Enter(entry, tree));
    }

    [Theory(DisplayName = "ORML-377 AC2 And(n, n) nested 20 levels is refused: a shared child counts on every path")]
    [MemberData(nameof(Entries))]
    public void A_shared_child_counts_once_per_path(string entry)
    {
        var term = StatementLimitTrees.Shared(20);
        Node tree = entry == "schema" ? StatementLimitTrees.TableOf(term) : StatementLimitTrees.DeleteOf(term);

        Refused(TooMany, "tree", () => Enter(entry, tree));
    }

    [Fact(DisplayName = "ORML-377 AC3 a view, a root that does not run, is refused over either limit")]
    public void A_view_over_a_limit_is_refused()
    {
        Node View(Node term) => new CreateView("v", new Select([new IntLit(1)], Where: new Where([term])));
        var deep = View(StatementLimitTrees.Term(Max - 2, new BoolLit(true)));
        var wide = View(StatementLimitTrees.Shared(20));
        Assert.Equal(Max + 1, StatementLimitTrees.Depth(deep));

        Refused(TooDeep, "tree", () => StatementCompiler.Compile(deep, Postgres, StatementKind.Write));
        Refused(TooMany, "tree", () => StatementCompiler.Compile(wide, SqliteProvider.Instance, StatementKind.Write));
    }

    [Fact(DisplayName = "ORML-377 AC3 a deep child beside a null slot of a schema tree is still measured")]
    public void A_deep_child_beside_a_null_slot_is_measured()
    {
        var tree = StatementLimitTrees.TableOf(
            new And(StatementLimitTrees.Term(Max - 2, new BoolLit(true)), null!));

        Refused(TooDeep, "tree", () => StatementCompiler.Compile(tree, Postgres, StatementKind.Write));
        Refused(TooDeep, "tree", () => StatementCompiler.RequiredBy(tree));
    }

    [Fact(DisplayName = "ORML-377 AC6 a null NodeList and a null node keep their own refusals")]
    public async Task Null_slots_keep_their_refusals()
    {
        var noList = new Delete(new TableRef("t"), new Where(null!));
        var noNode = new Select([new CaseWhen(null!, new IntLit(1))]);
        var inList = new Select([null!]);

        foreach (var (tree, kind, text) in new (Node, StatementKind, string)[]
        {
            (noList, StatementKind.Write, "Where holds a null node (Where.Terms)"),
            (noNode, StatementKind.Read, "CaseWhen holds a null node (CaseWhen.Condition)"),
            (inList, StatementKind.Read, "Select holds a null node (Select.Columns)"),
        })
        {
            var error = Assert.Throws<ArgumentException>(() => StatementCompiler.Compile(tree, Postgres, kind));
            Assert.Equal("tree", error.ParamName);
            Assert.StartsWith(text, error.Message, StringComparison.Ordinal);
        }

        await using var open = await OpenTarget.OpenAsync("context");
        var typed = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(noList));
        Assert.Equal("statement", typed.ParamName);
        Assert.StartsWith("Where holds a null node (Where.Terms)", typed.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-377 AC6 RequiredBy of a null tree and of a null NodeList fails as before")]
    public void Required_by_of_an_unreadable_tree_fails_as_before()
    {
        Assert.Throws<NullReferenceException>(() => StatementCompiler.RequiredBy(null!));
        Assert.Throws<ArgumentNullException>(
            () => StatementCompiler.RequiredBy(new Delete(new TableRef("t"), new Where(null!))));
    }

    [Fact(DisplayName = "ORML-377 AC6 a tree within the limits compiles to the same text, parameters and capabilities")]
    public void A_tree_within_the_limits_is_unchanged()
    {
        var term = new And(
            new Compare(CompareOp.Equal, new ColumnRef("a"), new Param(0, 5)),
            new Comparable(new JsonKeyText(new ColumnRef("d"), new StringLit("k")), JsonValueOrder.Number));
        var tree = StatementLimitTrees.DeleteOf(term);

        var statement = StatementCompiler.Compile(tree, Postgres, StatementKind.Write);

        var direct = Postgres.CreateSerializer().Serialize(tree);
        Assert.Equal(direct.Text, statement.Text);
        Assert.Equal(5, Assert.Single(statement.Parameters).Value);
        Assert.Equal([Capability.JsonDocument], StatementCompiler.RequiredBy(tree));
    }

    [Theory(DisplayName = "ORML-377 AC1 AC2 the typed-statement members refuse an over-limit tree before the database")]
    [MemberData(nameof(Places))]
    public async Task Typed_members_refuse_before_the_database(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var opened = open.Store.Opened;
        var target = open.Target;
        var deepWrite = StatementLimitTrees.DeleteDeep(Max + 1);
        var deepRead = new Select([new IntLit(1)], Where: new Where([StatementLimitTrees.Term(Max - 1, new BoolLit(true))]));
        var wideRead = new Select([new IntLit(1)], Where: new Where([StatementLimitTrees.Shared(20)]));
        Assert.Equal(Max + 1, StatementLimitTrees.Depth(deepRead));

        Refused(TooDeep, "statement", () => target.ExecuteAsync(deepWrite));
        Refused(TooDeep, "statement", () => target.ScalarAsync<int>(deepRead));
        Refused(TooDeep, "statement", () => target.RowsAsync(deepRead, _ => 1));
        Refused(TooMany, "statement", () => target.ExecuteAsync(wideRead));
        Refused(TooMany, "statement", () => target.ScalarAsync<int>(wideRead));
        Refused(TooMany, "statement", () => target.RowsAsync(wideRead, _ => 1));
        Refused(TooDeep, "statement", () => target.ExecuteAsync(StatementLimitTrees.TableDeep(Max + 1)));

        Assert.Empty(open.Store.Commands);
        Assert.Equal(opened, open.Store.Opened);
    }

    [Theory(DisplayName = "ORML-377 AC1 AC2 the typed-statement members run a tree at a limit")]
    [MemberData(nameof(Places))]
    public async Task Typed_members_run_a_tree_at_the_limit(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);

        await open.Target.ExecuteAsync(StatementLimitTrees.DeleteDeep(Max));
        await open.Target.ExecuteAsync(Wide("data", Nodes));

        Assert.Equal(2, open.Store.Commands.Count);
    }

    [Theory(DisplayName = "ORML-377 AC6 the typed-statement members never read the Children of a foreign node")]
    [MemberData(nameof(Places))]
    public async Task Typed_members_do_not_read_a_foreign_node(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var shallow = new ForeignNode(new BoolLit(true));
        var deep = new ForeignNode(StatementLimitTrees.Term(Max, new BoolLit(true)));

        foreach (var foreign in new[] { shallow, deep })
        {
            var error = Sync.Throws<ArgumentException>(
                () => open.Target.ExecuteAsync(StatementLimitTrees.DeleteOf(foreign)));
            Assert.Equal("statement", error.ParamName);
            Assert.Contains("defined outside the OrmLite runtime", error.Message, StringComparison.Ordinal);
            Assert.Equal(0, foreign.Reads);
        }
        Assert.Empty(open.Store.Commands);
    }

    [Fact(DisplayName = "ORML-377 AC1 the compiler measures what is under a foreign node")]
    public void The_compiler_measures_a_foreign_node()
    {
        var foreign = new ForeignNode(StatementLimitTrees.Term(Max - 2, new BoolLit(true)));
        var tree = StatementLimitTrees.DeleteOf(foreign);

        Refused(TooDeep, "tree", () => StatementCompiler.Compile(tree, Postgres, StatementKind.Write));

        Assert.Equal(1, foreign.Reads);
    }

    [Fact(DisplayName = "ORML-377 AC1 RequiredBy measures what is under a foreign node")]
    public void Required_by_measures_a_foreign_node()
    {
        var foreign = new ForeignNode(StatementLimitTrees.Term(Max - 2, new BoolLit(true)));

        Refused(TooDeep, "tree", () => StatementCompiler.RequiredBy(StatementLimitTrees.DeleteOf(foreign)));

        Assert.Equal(1, foreign.Reads);
    }

    [Fact(DisplayName = "ORML-377 AC6 a foreign node within the limits compiles as before")]
    public void A_foreign_node_within_the_limits_compiles()
    {
        var tree = StatementLimitTrees.DeleteOf(new ForeignNode(new ColumnRef("seen")));

        var statement = StatementCompiler.Compile(tree, Postgres, StatementKind.Write);

        Assert.Contains("\"seen\"", statement.Text, StringComparison.Ordinal);
        Assert.Empty(StatementCompiler.RequiredBy(tree));
    }

    // The arms of Writes and the controls beside them. The figures are read off the two serializers by hand, one per
    // child of Children(); the marker row below holds them to what the serializers write.
    private static readonly Dictionary<string, (int[] Writes, Func<Node[], Node> Build)> Arms = new(StringComparer.Ordinal)
    {
        ["comparable-number"] = ([2], c => new Comparable(c[0], JsonValueOrder.Number)),
        ["comparable-boolean"] = ([2], c => new Comparable(c[0], JsonValueOrder.Boolean)),
        ["comparable-text"] = ([1], c => new Comparable(c[0], JsonValueOrder.Text)),
        ["contains-string"] = ([2, 2, 1], c => new JsonArrayContainsString(c[0], c[1], c[2])),
        ["contains-any"] = ([4, 4, 1, 1, 1], c => new JsonArrayContainsAny(c[0], c[1], [c[2], c[3], c[4]])),
        ["moved-number"] = ([2, 2, 1], c => new MovedNumberOrEpochMillis(c[0], c[1], c[2])),
        ["custom-instant"] = ([4], c => new CustomFieldRead(c[0], "f", CustomFieldKind.Instant)),
        ["custom-text"] = ([2], c => new CustomFieldRead(c[0], "f", CustomFieldKind.Text)),
        ["custom-number"] = ([2], c => new CustomFieldRead(c[0], "f", CustomFieldKind.Number)),
        ["custom-boolean"] = ([2], c => new CustomFieldRead(c[0], "f", CustomFieldKind.Boolean)),
        ["custom-present"] = ([1], c => new CustomFieldRead(c[0], "f", CustomFieldKind.Present)),
    };

    public static TheoryData<string, int> Slots()
    {
        var slots = new TheoryData<string, int>();
        foreach (var (arm, (writes, _)) in Arms)
            for (var i = 0; i < writes.Length; i++)
                slots.Add(arm, i);
        return slots;
    }

    [Theory(DisplayName = "ORML-377 AC2 a child a serializer writes several times counts that many times")]
    [MemberData(nameof(Slots))]
    public void A_repeated_child_counts_every_write(string arm, int slot)
    {
        Enter("required", Weighted(arm, slot, Nodes));

        Refused(TooMany, "tree", () => Enter("required", Weighted(arm, slot, Nodes + 1)));
    }

    [Theory(DisplayName = "ORML-377 AC2 Writes equals the most times either provider writes the child")]
    [MemberData(nameof(Slots))]
    public void Writes_matches_the_serializers(string arm, int slot)
    {
        var (writes, build) = Arms[arm];
        var children = writes.Select((_, i) => (Node)new ColumnRef(i == slot ? "marked" : "plain")).ToArray();
        var node = build(children);

        var sqlite = Occurrences(SqliteProvider.Instance, node);
        var postgres = Occurrences(Postgres, node);

        Assert.Equal(writes[slot], Math.Max(sqlite, postgres));
        Assert.Equal(writes[slot], StatementLimits.Writes(node, slot));
    }

    [Fact(DisplayName = "ORML-377 AC2 the writes of nested repeating nodes multiply")]
    public void Nested_writes_multiply()
    {
        Node Compared(int levels) => StatementLimitTrees.DeleteOf(StatementLimitTrees.Wrapped(
            new BoolLit(true), levels, n => new Comparable(n, JsonValueOrder.Number)));
        var key = new StringLit("k");
        var contained = StatementLimitTrees.DeleteOf(StatementLimitTrees.Wrapped(
            new ColumnRef("d"), 20, n => new JsonArrayContainsString(n, key, key)));

        Enter("required", Compared(18));
        Refused(TooMany, "tree", () => Enter("required", Compared(19)));
        Refused(TooMany, "tree", () => StatementCompiler.Compile(contained, Postgres, StatementKind.Write));
    }

    // A delete whose weighted count is `total`: Delete, TableRef, Where, the arm, a flat list in `slot` counted by that
    // slot's writes, a column in every other child, and literals beside the arm to make up the figure.
    private static Node Weighted(string arm, int slot, int total)
    {
        const int items = 150_000;
        var (writes, build) = Arms[arm];
        var leaf = new IntLit(1);
        var children = writes.Select((_, i) => i == slot
            ? new Call(Fn.Coalesce, NodeList.Of(Enumerable.Repeat<Node>(leaf, items)))
            : (Node)new ColumnRef("c")).ToArray();
        var counted = 4 + writes.Select((times, i) => times * (i == slot ? items + 1 : 1)).Sum();
        var terms = new List<Node> { build(children) };
        terms.AddRange(Enumerable.Repeat<Node>(leaf, total - counted));
        return new Delete(new TableRef("t"), new Where(NodeList.Of(terms)));
    }

    private static int Occurrences(ISqlProvider provider, Node node) =>
        provider.CreateSerializer().Serialize(node).Text.Split("\"marked\"").Length - 1;

    private static Node Deep(string entry, int depth) =>
        entry == "schema" ? StatementLimitTrees.TableDeep(depth) : StatementLimitTrees.DeleteDeep(depth);

    // A tree of `total` nodes, one level of items under an IN list: a delete, or the check of a table.
    private static Node Wide(string entry, int total)
    {
        Node Items(int count) => new InList(new ColumnRef("a"), NodeList.Of(Enumerable.Repeat<Node>(new IntLit(1), count)));
        Func<Node, Node> root = entry == "schema" ? StatementLimitTrees.TableOf : StatementLimitTrees.DeleteOf;
        return root(Items(total - Count(root(Items(0)))));
    }

    // Nodes once per path, by the test's own walk.
    private static int Count(Node tree)
    {
        var count = 0;
        var stack = new Stack<Node>();
        stack.Push(tree);
        while (stack.TryPop(out var node))
        {
            count++;
            foreach (var child in node.Children()) stack.Push(child);
        }
        return count;
    }

    private static void Enter(string entry, Node tree)
    {
        if (entry == "required") StatementCompiler.RequiredBy(tree);
        else StatementCompiler.Compile(tree, Postgres, StatementKind.Write);
    }

    private static void Refused(string limit, string parameter, Action act)
    {
        var error = Assert.Throws<ArgumentException>(act);
        Assert.Equal(parameter, error.ParamName);
        Assert.Contains(limit, error.Message, StringComparison.Ordinal);
    }

    private static void Refused(string limit, string parameter, Func<Task> act)
    {
        var error = Sync.Throws<ArgumentException>(act);
        Assert.Equal(parameter, error.ParamName);
        Assert.Contains(limit, error.Message, StringComparison.Ordinal);
    }

    // A node of another assembly that counts how often its children are read.
    private sealed record ForeignNode(Node Inner) : Node
    {
        public int Reads { get; private set; }

        public override IReadOnlyList<Node> Children()
        {
            Reads++;
            return [Inner];
        }

        public override void Accept(INodeVisitor visitor) => Inner.Accept(visitor);
    }
}
