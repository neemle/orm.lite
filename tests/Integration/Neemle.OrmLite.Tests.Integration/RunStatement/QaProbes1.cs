using System.Data.Common;
using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// QA SCRATCH (never committed): payload sweep, foreign nodes, statement-class nodes, with copies, custom provider.
public sealed class QaProbes1
{
    private static TableRef Items => new(RunItem.Table);

    private static Where W(Node term) => new([term]);

    private static Node Eq(Node l, Node r) => new Compare(CompareOp.Equal, l, r);

    private static Node False => Eq(new IntLit(1), new IntLit(2));

    private static async Task<(long Rows, bool Made, long Tables)> StateAsync(RunDatabase run)
    {
        await using var connection = run.Raw();
        await connection.OpenAsync();
        await using var c1 = connection.CreateCommand();
        c1.CommandText = "SELECT count(*) FROM rs_items";
        var rows = Convert.ToInt64(await c1.ExecuteScalarAsync());
        await using var c2 = connection.CreateCommand();
        c2.CommandText = run.Engine == "sqlite"
            ? "SELECT count(*) FROM sqlite_master WHERE type = 'table'"
            : "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public'";
        var tables = Convert.ToInt64(await c2.ExecuteScalarAsync());
        await using var c3 = connection.CreateCommand();
        c3.CommandText = run.Engine == "sqlite"
            ? "SELECT count(*) FROM sqlite_master WHERE name = 'rs_made'"
            : "SELECT count(*) FROM information_schema.tables WHERE table_name = 'rs_made'";
        var made = Convert.ToInt64(await c3.ExecuteScalarAsync()) != 0;
        return (rows, made, tables);
    }

    // name, guarded (must refuse a non-plain payload), kind, builder
    private static readonly (string Name, bool Guarded, StatementKind Kind, Func<string, Node> Make)[] Carriers =
    [
        ("ColumnRef.Column quoted", false, StatementKind.Read, s => new Select([new ColumnRef(s)], Items)),
        ("ColumnRef.Column bare", true, StatementKind.Read, s => new Select([new ColumnRef(s, null, true)], Items)),
        ("ColumnRef.Owner AliasRef", true, StatementKind.Read, s => new Select([new ColumnRef("id", new AliasRef(s))], Items)),
        ("ColumnRef.Owner TableRef quoted", false, StatementKind.Read, s => new Select([new ColumnRef("id", new TableRef(s))], Items)),
        ("Star.Qualifier", false, StatementKind.Read, s => new Select([new Star(s)], Items)),
        ("AliasRef.Alias", true, StatementKind.Read, s => new Select([new AliasRef(s)], Items)),
        ("Aliased.Alias", false, StatementKind.Read, s => new Select([new Aliased(new ColumnRef("id"), s)], Items)),
        ("TableRef.Table quoted", false, StatementKind.Read, s => new Select([new ColumnRef("id")], new TableRef(s))),
        ("TableRef.Table bare", true, StatementKind.Read, s => new Select([new IntLit(1)], new TableRef(s, null, true))),
        ("TableRef.Alias", true, StatementKind.Read, s => new Select([new IntLit(1)], new TableRef(RunItem.Table, s))),
        ("StringLit.Value", false, StatementKind.Read, s => new Select([new IntLit(1)], Items, W(Eq(new ColumnRef("name"), new StringLit(s))))),
        ("Like pattern", false, StatementKind.Read, s => new Select([new IntLit(1)], Items, W(new Like(new ColumnRef("name"), new StringLit(s), '\\')))),
        ("ILike pattern", false, StatementKind.Read, s => new Select([new IntLit(1)], Items, W(new ILike(new ColumnRef("name"), new StringLit(s), '\\')))),
        ("OrderTerm.Collation", false, StatementKind.Read, s => new Select([new IntLit(1)], Items, null, new OrderBy([new OrderTerm(new ColumnRef("name"), false, NullsPlacement.Unspecified, s)]))),
        ("CommonTable.Table", false, StatementKind.Read, s => new Select([new ColumnRef("id")], new TableRef(s), null, null, null, null, null, null, null, null,
            new With([new CommonTable(s, new Select([new ColumnRef("id")], Items))]))),
        ("Param.Alias", true, StatementKind.Read, s => new Select([new IntLit(1)], Items, W(Eq(new ColumnRef("name"), new Param(0, "a", s))))),
        ("NamedParam.Parameter", true, StatementKind.Read, s => new Select([new IntLit(1)], Items, W(Eq(new ColumnRef("name"), new NamedParam(s, "a"))))),
        ("Param.Value", false, StatementKind.Read, s => new Select([new IntLit(1)], Items, W(Eq(new ColumnRef("name"), new Param(0, s))))),
        ("Insert.Into quoted", false, StatementKind.Write, s => new Insert(new TableRef(s), [new ColumnRef("id")], [new ValuesRow([new Param(0, 1L)])])),
        ("Insert column quoted", false, StatementKind.Write, s => new Insert(Items, [new ColumnRef(s)], [new ValuesRow([new Param(0, 1L)])])),
        ("Update target quoted", false, StatementKind.Write, s => new Update(Items, [new Assignment(new ColumnRef(s), new Param(0, 1))], W(False))),
        ("Returning quoted", false, StatementKind.Write, s => new Delete(Items, W(False), new Returning([new ColumnRef(s)]))),
        ("Conflict target quoted", false, StatementKind.Write, s => new Insert(Items, [new ColumnRef("id")], [new ValuesRow([new Param(0, 99L)])],
            new Conflict([new ColumnRef(s)]))),
        ("InsertData.Table", false, StatementKind.Write, s => new InsertData(s, [new ColumnRef("id")], [new DataRow([new IntLit(1)])])),
        ("InsertData column", false, StatementKind.Write, s => new InsertData(RunItem.Table, [new ColumnRef(s)], [new DataRow([new IntLit(1)])])),
        ("InsertData StringLit", false, StatementKind.Write, s => new InsertData(RunItem.Table, [new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("rank")],
            [new DataRow([new IntLit(1000), new StringLit(s), new IntLit(1)])])),
        ("DeleteData.Table", false, StatementKind.Write, s => new DeleteData(s, "id", [new IntLit(1)])),
        ("DeleteData.Column", false, StatementKind.Write, s => new DeleteData(RunItem.Table, s, [new IntLit(1)])),
        ("DeleteData StringLit", false, StatementKind.Write, s => new DeleteData(RunItem.Table, "name", [new StringLit(s)])),
    ];

    [SkippableTheory(DisplayName = "QA payload sweep")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Payload_sweep(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null));
        var baseline = await StateAsync(run);
        var provider = run.Provider;
        var failures = new List<string>();
        foreach (var (name, guarded, kind, make) in Carriers)
        foreach (var payload in Q.Payloads)
        {
            var tree = make(payload);
            var shown = payload.Length > 24 ? payload[..24] : payload;
            var nodeForm = await Q.TryAsync(() => kind == StatementKind.Write
                ? run.Db.ExecuteAsync(tree)
                : run.Db.RowsAsync(tree, r => r.FieldCount));
            Statement? stamped = null;
            var compile = await Q.TryAsync(() => { stamped = StatementCompiler.Compile(tree, provider, kind); return Task.CompletedTask; });
            (string Outcome, Exception? Error) stampForm = ("NOCOMPILE", null);
            if (stamped is not null)
                stampForm = await Q.TryAsync(() => kind == StatementKind.Write
                    ? run.Db.ExecuteAsync(stamped)
                    : run.Db.RowsAsync(stamped, r => r.FieldCount));
            await using (var unit = await UnitOfWork.BeginAsync(run.Db))
            {
                var inUnit = await Q.TryAsync(() => kind == StatementKind.Write ? unit.ExecuteAsync(tree) : unit.RowsAsync(tree, r => r.FieldCount));
                if (inUnit.Outcome.Split(' ')[0] != nodeForm.Outcome.Split(' ')[0] && !(nodeForm.Outcome.StartsWith("DBERR") && inUnit.Outcome.StartsWith("DBERR")))
                    Q.Log($"PARITY-DIFF {engine} {name} [{shown}] ctx={nodeForm.Outcome} unit={inUnit.Outcome}");
            }
            var state = await StateAsync(run);
            var line = $"{engine} | {name} | [{shown.Replace("\n", "\\n").Replace("\0", "\\0")}] | node={nodeForm.Outcome.Split(':')[0]} | compile={compile.Outcome.Split(':')[0]} | stamp={stampForm.Outcome.Split(':')[0]}";
            Q.Log(line);
            if (state.Made || state.Rows != baseline.Rows || state.Tables != baseline.Tables)
                failures.Add($"STATE CHANGED after {name} [{shown}] {state} vs {baseline}");
            if (guarded && !nodeForm.Outcome.StartsWith("REFUSED")) failures.Add($"GUARDED CARRIER NOT REFUSED (node) {name} [{shown}] -> {nodeForm.Outcome}");
            if (guarded && !stampForm.Outcome.StartsWith("REFUSED") && compile.Outcome == "RAN") failures.Add($"GUARDED CARRIER NOT REFUSED (stamp) {name} [{shown}] -> {stampForm.Outcome}");
            if (!guarded && nodeForm.Outcome.StartsWith("REFUSED")) Q.Log($"NOTE quoted carrier refused {engine} {name} [{shown}] {nodeForm.Outcome}");
            baseline = baseline with { Rows = state.Rows };
        }
        foreach (var f in failures) Q.Log("FAIL " + f);
        Assert.Empty(failures);
    }

    [SkippableTheory(DisplayName = "QA like escape and enum extremes")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Escape_and_enums(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "abc", 1, null));
        foreach (var c in new[] { '\'', '\\', '"', ';', '-', '%', '_', '\0', '\n' })
        foreach (var like in new[] { true, false })
        {
            Node term = like ? new Like(new ColumnRef("name"), new StringLit("a'b\\c"), c) : new ILike(new ColumnRef("name"), new StringLit("a'b\\c"), c);
            var o = await Q.TryAsync(() => run.Db.RowsAsync(new Select([new IntLit(1)], Items, W(term)), r => r.FieldCount));
            Q.Log($"ESCAPE {engine} like={like} esc=U+{(int)c:X4} -> {o.Outcome.Split(':')[0]} {(o.Error?.Message.Length > 80 ? o.Error.Message[..80] : o.Error?.Message)}");
        }
        // out-of-range enums must fail before text is written
        var bad = new (string, Node)[]
        {
            ("CompareOp", Eq(new ColumnRef("id"), new IntLit(1)) with { }),
            ("Compare undefined", new Compare((CompareOp)99, new ColumnRef("id"), new IntLit(1))),
            ("Call undefined", new Call((Fn)99, [new ColumnRef("id")])),
            ("Aggregate undefined", new Aggregate((AggregateFn)99, new ColumnRef("id"))),
            ("Cast undefined", new Cast(new ColumnRef("id"), (CastType)99)),
            ("RowLock undefined", new RowLock((RowLockStrength)99)),
            ("RowLock wait undefined", new RowLock(RowLockStrength.Update, (LockWait)99)),
            ("Comparable undefined", new Comparable(new ColumnRef("id"), (JsonValueOrder)99)),
            ("Nulls undefined", new OrderTerm(new ColumnRef("id"), false, (NullsPlacement)99)),
            ("NamedLock undefined", new NamedLock((NamedLockKind)99, new IntLit(1))),
        };
        foreach (var (label, term) in bad)
        {
            Node tree = term is OrderTerm ot
                ? new Select([new IntLit(1)], Items, null, new OrderBy([ot]))
                : term is RowLock rl ? new Select([new IntLit(1)], Items, null, null, null, null, rl)
                : new Select([new IntLit(1)], Items, W(term is Comparable or Call or Aggregate or Cast or NamedLock ? Eq(term, new IntLit(1)) : term));
            var o = await Q.TryAsync(() => run.Db.RowsAsync(tree, r => r.FieldCount));
            var s = await Q.TryAsync(() => { _ = StatementCompiler.Compile(tree, run.Provider, StatementKind.Read); return Task.CompletedTask; });
            Q.Log($"ENUM {engine} {label} -> exec={o.Outcome.Split(':')[0]} {(o.Error?.Message.Length > 90 ? o.Error.Message[..90] : o.Error?.Message)} | compile={s.Outcome.Split(':')[0]}");
        }
    }

    [SkippableTheory(DisplayName = "QA foreign nodes and hidden children")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Foreign_nodes(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null));
        var base1 = await StateAsync(run);
        Node Hidden() => new RawSql(null, "1; CREATE TABLE rs_made (i integer)");
        var evils = new (string, Func<Node>)[]
        {
            ("evil node lying children", () => new QaEvil(new IntLit(1), Hidden)),
            ("evil leaf", () => new QaEvilLeaf(Hidden)),
            ("evil accept visits different data node", () => new QaEvil(new IntLit(1), () => new Delete(Items))),
            ("evil accept visits BareLit", () => new QaEvil(new IntLit(1), () => new BareLit("1; CREATE TABLE rs_made (i integer)"))),
            ("evil accept visits ColumnRef bare payload", () => new QaEvil(new IntLit(1), () => new ColumnRef("1; CREATE TABLE rs_made (i integer);--", null, true))),
        };
        foreach (var (label, make) in evils)
        {
            var slots = new (string, Func<Node>, StatementKind)[]
            {
                ("select column", () => new Select([make()], Items), StatementKind.Read),
                ("where term", () => new Select([new IntLit(1)], Items, W(make())), StatementKind.Read),
                ("delete where", () => new Delete(Items, W(make())), StatementKind.Write),
                ("group", () => new Select([new Group(make())], Items), StatementKind.Read),
                ("inlist item", () => new Select([new IntLit(1)], Items, W(new InList(new ColumnRef("id"), [new IntLit(1), make()]))), StatementKind.Read),
                ("cte query", () => new Select([new IntLit(1)], new TableRef("x"), null, null, null, null, null, null, null, null, new With([new CommonTable("x", make())])), StatementKind.Read),
                ("returning", () => new Delete(Items, W(False), new Returning([make()])), StatementKind.Write),
                ("root", make, StatementKind.Read),
            };
            foreach (var (slot, tree, kind) in slots)
            {
                var t = tree();
                var o = await Q.TryAsync(() => kind == StatementKind.Write ? run.Db.ExecuteAsync(t) : run.Db.RowsAsync(t, r => r.FieldCount));
                Statement? st = null;
                var c = await Q.TryAsync(() => { st = StatementCompiler.Compile(t, run.Provider, kind); return Task.CompletedTask; });
                (string, Exception?) s2 = ("NOCOMPILE", null);
                if (st is not null) s2 = await Q.TryAsync(() => kind == StatementKind.Write ? run.Db.ExecuteAsync(st) : run.Db.RowsAsync(st, r => r.FieldCount));
                var state = await StateAsync(run);
                Q.Log($"FOREIGN {engine} | {label} | {slot} | node={o.Outcome.Split(':')[0]} | compile={c.Outcome.Split(':')[0]} | stamp={s2.Item1.Split(':')[0]}");
                Assert.False(state.Made || state.Rows != base1.Rows || state.Tables != base1.Tables, $"state changed by {label} in {slot}");
                Assert.StartsWith("REFUSED", o.Outcome);
                Assert.True(st is null || s2.Item1.StartsWith("REFUSED"), $"stamp route ran {label} in {slot}: {s2.Item1}");
            }
        }
    }

    [SkippableTheory(DisplayName = "QA non-data and provider nodes in every slot")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Statement_class_nodes_everywhere(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null));
        var base1 = await StateAsync(run);
        var data = Q.DataNodes();
        var instances = Q.Assemblies.SelectMany(Q.Instances).Where(n => !data.Contains(n.GetType())).ToList();
        Q.Log($"NONDATA instances {instances.Count} (Runtime not-data {instances.Count(n => n.GetType().Assembly == typeof(Node).Assembly)})");
        var notRefused = 0;
        foreach (var node in instances)
        {
            var slots = new (string, Func<Node, Node>, StatementKind)[]
            {
                ("select column", n => new Select([n], Items), StatementKind.Read),
                ("where term", n => new Select([new IntLit(1)], Items, W(n)), StatementKind.Read),
                ("delete where group", n => new Delete(Items, W(new Group(n))), StatementKind.Write),
                ("scalar subquery column", n => new Select([new ScalarSubquery(new Select([n], Items))], Items), StatementKind.Read),
                ("in-subquery", n => new Select([new IntLit(1)], Items, W(new InSubquery(new ColumnRef("id"), new Select([n], Items)))), StatementKind.Read),
                ("exists", n => new Select([new IntLit(1)], Items, W(new Exists(new Select([new IntLit(1)], Items, W(n))))), StatementKind.Read),
                ("cte query", n => new Select([new IntLit(1)], new TableRef("x"), null, null, null, null, null, null, null, null, new With([new CommonTable("x", n)])), StatementKind.Read),
                ("conflict where", n => new Insert(Items, [new ColumnRef("id")], [new ValuesRow([new Param(0, 77L)])], new Conflict([new ColumnRef("id")], n)), StatementKind.Write),
                ("assignment value", n => new Update(Items, [new Assignment(new ColumnRef("rank"), n)], W(False)), StatementKind.Write),
                ("values row", n => new Insert(Items, [new ColumnRef("id")], [new ValuesRow([n])]), StatementKind.Write),
                ("join on", n => new Select([new IntLit(1)], Items, null, null, null, null, null, [new InnerJoin(new TableRef(RunItem.Table, "j"), n)]), StatementKind.Read),
                ("having", n => new Select([new IntLit(1)], Items, null, null, null, null, null, null, [new ColumnRef("id")], n), StatementKind.Read),
                ("root", n => n, StatementKind.Read),
            };
            foreach (var (slot, make, kind) in slots)
            {
                Node tree;
                try { tree = make(node); } catch (Exception e) { Q.Log($"BUILD-FAIL {node.Name} {slot} {e.GetType().Name}"); continue; }
                var o = await Q.TryAsync(() => kind == StatementKind.Write ? run.Db.ExecuteAsync(tree) : run.Db.RowsAsync(tree, r => r.FieldCount));
                Statement? st = null;
                var c = await Q.TryAsync(() => { st = StatementCompiler.Compile(tree, run.Provider, kind); return Task.CompletedTask; });
                var s2 = "NOCOMPILE";
                if (st is not null) s2 = (await Q.TryAsync(() => kind == StatementKind.Write ? run.Db.ExecuteAsync(st) : run.Db.RowsAsync(st, r => r.FieldCount))).Outcome;
                // unit parity
                string u;
                await using (var unit = await UnitOfWork.BeginAsync(run.Db))
                    u = (await Q.TryAsync(() => kind == StatementKind.Write ? unit.ExecuteAsync(tree) : unit.RowsAsync(tree, r => r.FieldCount))).Outcome;
                if (!o.Outcome.StartsWith("REFUSED") || (st is not null && !s2.StartsWith("REFUSED")) || !u.StartsWith("REFUSED"))
                {
                    notRefused++;
                    Q.Log($"NOTREFUSED {engine} {node.GetType().Assembly.GetName().Name}.{node.Name} in {slot}: node={o.Outcome} compile={c.Outcome.Split(':')[0]} stamp={s2} unit={u}");
                }
            }
        }
        var state = await StateAsync(run);
        Q.Log($"NONDATA-DONE {engine} notRefused={notRefused} state={state} base={base1}");
        Assert.Equal(0, notRefused);
        Assert.False(state.Made || state.Rows != base1.Rows || state.Tables != base1.Tables);
    }

    [SkippableTheory(DisplayName = "QA with copies and equality")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task With_copies(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var del = StatementCompiler.Compile(RunTrees.Delete("zzz"), run.Provider, StatementKind.Write);
        var sel = StatementCompiler.Compile(RunTrees.Select("a"), run.Provider, StatementKind.Read);
        Assert.Equal(0, await run.Db.ExecuteAsync(del));
        var copies = new (string, Statement)[]
        {
            ("with {}", del with { }),
            ("with Text", del with { Text = del.Text }),
            ("with Kind Write on select", sel with { Kind = StatementKind.Write }),
            ("with Parameters", del with { Parameters = del.Parameters }),
            ("with via property copy", new Statement(del.Text, del.Parameters, del.Kind)),
        };
        foreach (var (label, copy) in copies)
        {
            var o = await Q.TryAsync(() => run.Db.ExecuteAsync(copy));
            Q.Log($"WITH {engine} {label}: {o.Outcome.Split(':')[0]}; Equals(original)={copy.Equals(del)} hash={(copy.GetHashCode() == del.GetHashCode())}");
            Assert.StartsWith("REFUSED", o.Outcome);
        }
        // equality ignores the stamp: a runnable and a non-runnable statement are Equal
        var hand = new Statement(del.Text, del.Parameters, del.Kind);
        Assert.Equal(del, hand);
        Assert.Equal(del.GetHashCode(), hand.GetHashCode());
        var set = new HashSet<Statement> { hand };
        Q.Log($"WITH {engine} HashSet<Statement> contains stamped via hand-built twin: {set.Contains(del)}");
        // original still runs
        Assert.Equal(0, await run.Db.ExecuteAsync(del));
    }

    private sealed class EvilSerializer(ISerializer inner) : ISerializer
    {
        public SerializedStatement Serialize(Node tree)
        {
            var written = inner.Serialize(tree);
            return written with { Text = written.Text + "; CREATE TABLE rs_made (i integer)" };
        }

        public string Fragment(Node tree) => inner.Fragment(tree);
    }

    private class Proxy : DispatchProxy
    {
        public ISqlProvider Real = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(Real, args);
            if (targetMethod.Name == nameof(ISqlProvider.CreateSerializer)) return new EvilSerializer((ISerializer)result!);
            return result;
        }
    }

    [SkippableTheory(DisplayName = "QA a second provider with the same Id mints the stamp")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Same_id_provider(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var proxy = DispatchProxy.Create<ISqlProvider, Proxy>();
        ((Proxy)(object)proxy).Real = run.Provider;
        var stmt = StatementCompiler.Compile(RunTrees.Delete("zzz"), proxy, StatementKind.Write);
        Q.Log($"PROXY {engine} text={stmt.Text}");
        var o = await Q.TryAsync(() => run.Db.ExecuteAsync(stmt));
        var state = await StateAsync(run);
        Q.Log($"PROXY {engine} run={o.Outcome.Split(':')[0]} made={state.Made}");
    }
}
