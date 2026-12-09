using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

/// <summary>
/// ORML-377 on a real database: a statement tree over the depth or the node limit is refused before any command, a tree
/// at the depth limit executes, and the serializer arms that write a child several times still run. The engine version
/// the at-the-limit row ran on is written to the test output.
/// </summary>
public abstract class StatementLimitSuite(string engine, ITestOutputHelper output)
{
    private const int MaxDepth = 1000;
    private const string TooDeep = "deeper than 1000 levels";
    private const string TooMany = "more than 1000000 nodes";

    [SkippableFact(DisplayName = "ORML-377 AC7 a tree over a limit is refused before any command, on the context and in a unit")]
    public async Task Over_a_limit_is_refused_before_any_command()
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var deep = DeleteOf(Term(MaxDepth - 1));
        var wide = DeleteOf(Shared(20));
        var read = CountOf(Term(MaxDepth - 1));
        var sent = run.Sink.Statements.Count;

        Refused(TooDeep, "statement", () => run.Db.ExecuteAsync(deep));
        Refused(TooMany, "statement", () => run.Db.ExecuteAsync(wide));
        Refused(TooDeep, "statement", () => run.Db.ScalarAsync<long>(read));
        Refused(TooDeep, "statement", () => run.Db.RowsAsync(read, r => r.GetInt64(0)));
        Refused(TooDeep, "tree", () => StatementCompiler.Compile(deep, run.Provider, StatementKind.Write));
        Refused(TooMany, "tree", () => StatementCompiler.Compile(wide, run.Provider, StatementKind.Write));
        Refused(TooDeep, "tree", () => StatementCompiler.RequiredBy(deep));
        Assert.Equal(sent, run.Sink.Statements.Count);

        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            var before = run.Sink.Statements.Count;
            Refused(TooDeep, "statement", () => unit.ExecuteAsync(deep));
            Refused(TooMany, "statement", () => unit.ExecuteAsync(wide));
            Refused(TooDeep, "statement", () => unit.ScalarAsync<long>(read));
            Refused(TooDeep, "statement", () => unit.RowsAsync(read, r => r.GetInt64(0)));
            Assert.Equal(before, run.Sink.Statements.Count);
            await unit.CommitAsync();
        }

        Assert.Equal(1, await run.CountAsync());
    }

    [SkippableFact(DisplayName = "ORML-377 AC7 a left-leaning And chain at depth 1000 executes")]
    public async Task A_tree_at_the_depth_limit_executes()
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "a", 1, null), (3, "b", 1, null));
        var chain = AndChain(MaxDepth - 2, new Compare(CompareOp.Equal, new ColumnRef("name"), new Param(0, "a")));
        var delete = DeleteOf(chain);
        Assert.Equal(MaxDepth, Depth(delete));
        output.WriteLine(engine + " " + await VersionAsync(run) + ": And chain at depth " + Depth(delete));

        Assert.Equal(2, await run.Db.ScalarAsync<long>(CountOf(chain)));
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            Assert.Equal(2, await unit.ExecuteAsync(delete));
        }
        Assert.Equal(2, await run.Db.ExecuteAsync(StatementCompiler.Compile(delete, run.Provider, StatementKind.Write)));
        Assert.Equal(1, await run.CountAsync());
    }

    [SkippableFact(DisplayName = "ORML-377 AC8 the arms that write a child several times run within the limits and are refused over them")]
    public async Task Repeating_arms_run_and_are_counted()
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var document = new Cast(
            new StringLit("{\"k\":[\"v\"],\"n\":1,\"b\":true,\"s\":\"x\",\"t\":\"2026-01-02T03:04:05Z\"}"), CastType.Json);
        Node Read(string key) => new JsonKeyText(document, new StringLit(key));
        Node Field(string key, CustomFieldKind kind) => new IsNotNull(new CustomFieldRead(document, key, kind));
        var terms = new Node[]
        {
            new IsNotNull(new Comparable(Read("n"), JsonValueOrder.Number)),
            new IsNotNull(new Comparable(Read("b"), JsonValueOrder.Boolean)),
            new IsNotNull(new Comparable(Read("s"), JsonValueOrder.Text)),
            new JsonArrayContainsString(document, new StringLit("k"), new StringLit("v")),
            new JsonArrayContainsAny(document, new StringLit("k"), [new StringLit("v"), new StringLit("w")]),
            new IsNotNull(new MovedNumberOrEpochMillis(document, new StringLit("n"), new ClockNow())),
            Field("t", CustomFieldKind.Instant),
            Field("s", CustomFieldKind.Text),
            Field("n", CustomFieldKind.Number),
            Field("b", CustomFieldKind.Boolean),
            Field("s", CustomFieldKind.Present),
        };

        foreach (var term in terms)
        {
            Assert.Equal(1, await run.Db.ScalarAsync<long>(CountOf(term)));
            Assert.Contains(Capability.JsonDocument, StatementCompiler.RequiredBy(CountOf(term)));
        }

        var nested = CountOf(new IsNotNull(Wrapped(new IntLit(1), 19, n => new Comparable(n, JsonValueOrder.Number))));
        Refused(TooMany, "statement", () => run.Db.ScalarAsync<long>(nested));
        Refused(TooMany, "tree", () => StatementCompiler.Compile(nested, run.Provider, StatementKind.Read));
    }

    [SkippableFact(DisplayName = "ORML-377 AC8 foreign nodes and null slots are measured or left to their own refusals")]
    public async Task Foreign_nodes_and_null_slots()
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var shallow = new Foreign(new BoolLit(true));
        var deep = new Foreign(Term(MaxDepth - 2));

        var typed = Refusal(() => run.Db.ExecuteAsync(DeleteOf(deep)));
        Assert.Contains("defined outside the OrmLite runtime", typed.Message, StringComparison.Ordinal);
        Assert.Equal(0, deep.Reads);
        Refused(TooDeep, "tree", () => StatementCompiler.Compile(DeleteOf(deep), run.Provider, StatementKind.Write));
        Assert.Equal(1, deep.Reads);
        Refused(TooDeep, "tree", () => StatementCompiler.RequiredBy(DeleteOf(deep)));
        Assert.NotEmpty(StatementCompiler.Compile(DeleteOf(shallow), run.Provider, StatementKind.Write).Text);

        var noList = new Delete(new TableRef(RunItem.Table), new Where(null!));
        Assert.Contains("Where.Terms", Refusal(() => run.Db.ExecuteAsync(noList)).Message, StringComparison.Ordinal);
        Assert.Contains(
            "Where.Terms",
            Assert.Throws<ArgumentException>(
                () => StatementCompiler.Compile(noList, run.Provider, StatementKind.Write)).Message,
            StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => StatementCompiler.RequiredBy(noList));

        var noNode = CountOf(new CaseWhen(null!, new BoolLit(true)));
        Assert.Contains("CaseWhen.Condition", Refusal(() => run.Db.ScalarAsync<long>(noNode)).Message, StringComparison.Ordinal);
        var beside = CountOf(new And(Term(MaxDepth - 2), null!));
        Refused(TooDeep, "tree", () => StatementCompiler.Compile(beside, run.Provider, StatementKind.Read));
        Assert.Equal(1, await run.CountAsync());
    }

    private static Delete DeleteOf(Node term) => new(new TableRef(RunItem.Table), new Where([term]));

    private static Select CountOf(Node term) =>
        new([new Call(Fn.Count, [new Star()])], new TableRef(RunItem.Table), new Where([term]));

    private static Node Wrapped(Node bottom, int levels, Func<Node, Node> wrap)
    {
        for (var i = 0; i < levels; i++) bottom = wrap(bottom);
        return bottom;
    }

    // A term that is `depth` levels deep; under a Delete or a Select and its Where it makes a tree two levels deeper.
    private static Node Term(int depth) => Wrapped(new BoolLit(true), depth - 1, n => new Not(n));

    private static Node Shared(int levels) => Wrapped(new BoolLit(true), levels, n => new And(n, n));

    // A left-leaning And chain over `leaf`, `depth` levels deep.
    private static Node AndChain(int depth, Node leaf) =>
        Wrapped(leaf, depth - Depth(leaf), n => new And(n, leaf));

    private static int Depth(Node tree)
    {
        var deepest = 0;
        var stack = new Stack<(Node Node, int Depth)>();
        stack.Push((tree, 1));
        while (stack.TryPop(out var entry))
        {
            deepest = Math.Max(deepest, entry.Depth);
            foreach (var child in entry.Node.Children()) stack.Push((child, entry.Depth + 1));
        }
        return deepest;
    }

    private async Task<string> VersionAsync(RunDatabase run)
    {
        await using DbConnection connection = run.Raw();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = engine == "sqlite" ? "SELECT sqlite_version()" : "SHOW server_version";
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static ArgumentException Refusal(Func<Task> call)
    {
        // The refusal is thrown by the call itself, before any task exists.
        try
        {
            call().ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);
        }
        catch (ArgumentException refused)
        {
            return refused;
        }
        throw new Xunit.Sdk.XunitException("the call was not refused");
    }

    private static void Refused(string limit, string parameter, Func<Task> call)
    {
        var error = Refusal(call);
        Assert.Equal(parameter, error.ParamName);
        Assert.Contains(limit, error.Message, StringComparison.Ordinal);
    }

    private static void Refused(string limit, string parameter, Action act)
    {
        var error = Assert.Throws<ArgumentException>(act);
        Assert.Equal(parameter, error.ParamName);
        Assert.Contains(limit, error.Message, StringComparison.Ordinal);
    }

    // A node of another assembly that counts how often its children are read.
    private sealed record Foreign(Node Inner) : Node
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

public sealed class StatementLimitTests(ITestOutputHelper output) : StatementLimitSuite("sqlite", output);
