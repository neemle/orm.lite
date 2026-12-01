using System.Diagnostics;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// QA SCRATCH (never committed): cancellation, leases, constraints, unit states, ForReads, nulls.
public sealed class QaProbes2
{
    private static TableRef Items => new(RunItem.Table);

    private static Where W(Node term) => new([term]);

    private static Node Eq(Node l, Node r) => new Compare(CompareOp.Equal, l, r);

    private static async Task BulkAsync(RunDatabase run, int rows)
    {
        await using var c = run.Raw();
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = run.Engine == "sqlite"
            ? $"WITH RECURSIVE s(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM s WHERE i < {rows}) INSERT INTO rs_items (id, name, rank) SELECT i, 'n' || i, i FROM s"
            : $"INSERT INTO rs_items (id, name, rank) SELECT i, 'n' || i, i FROM generate_series(1, {rows}) i";
        await cmd.ExecuteNonQueryAsync();
    }

    private static Node HeavyCount(int joins)
    {
        var js = new List<Node>();
        var names = new[] { "b", "c", "d", "e" };
        for (var i = 0; i < joins; i++)
            js.Add(new InnerJoin(new TableRef(RunItem.Table, names[i]), Eq(new IntLit(1), new IntLit(1))));
        return new Select([new Call(Fn.Count, [new Star()])], new TableRef(RunItem.Table, "a"), null, null, null, null, null, NodeList.Of(js));
    }

    private static async Task<long> ActiveBackendsAsync(RunDatabase run)
    {
        if (run.Engine != "postgres") return -1;
        await using var c = run.Raw();
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND state = 'active' AND pid <> pg_backend_pid()";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }


    [SkippableTheory(DisplayName = "QA writer gate wait is cancellable and gives nothing away")]
    [InlineData("sqlite")]
    public async Task Gate_wait_cancel(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null));
        using var lane = DbLane.Enter(DbLaneKind.Request);
        await using var holder = await UnitOfWork.BeginAsync(run.Db);
        Assert.Equal(1, await holder.ExecuteAsync(RunTrees.Delete("a")));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var sw = Stopwatch.StartNew();
        var o = await Q.TryAsync(() => run.Db.ExecuteAsync(RunTrees.Delete("b"), cts.Token));
        Q.Log($"GATE {engine}: context write while a unit holds the writer: {o.Outcome} after {sw.ElapsedMilliseconds} ms; held={lane.HeldLeases}");
        await holder.CommitAsync();
        Assert.Equal(1, await run.Db.ExecuteAsync(RunTrees.Delete("b")));
        Q.Log($"GATE {engine}: after the unit committed a context write runs; peak={lane.PeakLeases} held={lane.HeldLeases}");
    }

    [SkippableTheory(DisplayName = "QA leases on failure and refusal")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Leases_on_failure(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, "dup"), (2, "b", 1, null));
        using var lane = DbLane.Enter(DbLaneKind.Request);
        var dup = await Q.TryAsync(() => run.Db.ExecuteAsync(RunTrees.Insert(9, "z", "dup")));
        var bad = await Q.TryAsync(() => run.Db.ExecuteAsync(new Delete(new TableRef("no_such_table"))));
        var refused = await Q.TryAsync(() => run.Db.ExecuteAsync(new RawSql(null, "x")));
        var cap = await Q.TryAsync(() => run.Db.RowsAsync(new Select([new IntLit(1)], Items, null, null, null, null, new RowLock(RowLockStrength.Update, LockWait.NoWait)), r => r.FieldCount));
        Q.Log($"LEASE {engine}: dup={dup.Outcome} bad={bad.Outcome.Split(':')[0]} refused={refused.Outcome.Split(':')[0]} cap={cap.Outcome.Split(':')[0]}; peak={lane.PeakLeases} held={lane.HeldLeases}");
        Assert.Equal(0, lane.HeldLeases);
        // the failed write on SQLite must not hold the gate
        Assert.Equal(1, await run.Db.ExecuteAsync(RunTrees.Delete("b")));
        Assert.Equal(0, lane.HeldLeases);
    }

    [SkippableTheory(DisplayName = "QA constraint kinds through the executor and the unit afterwards")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Constraint_kinds(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await using (var c = run.Raw())
        {
            await c.OpenAsync();
            foreach (var sql in new[]
            {
                "CREATE TABLE rs_child (id bigint PRIMARY KEY, parent bigint NOT NULL REFERENCES rs_items(id))",
                "CREATE TABLE rs_chk (id bigint PRIMARY KEY, v integer NOT NULL CONSTRAINT ck_v CHECK (v > 0))",
            })
            {
                await using var cmd = c.CreateCommand();
                cmd.CommandText = sql;
                await cmd.ExecuteNonQueryAsync();
            }
        }
        await run.SeedAsync((1, "a", 1, "dup"));
        Node Ins(string table, params (string, object?)[] cols) => new Insert(new TableRef(table), [.. cols.Select(c => (Node)new ColumnRef(c.Item1))],
            [new ValuesRow([.. cols.Select((c, i) => (Node)new Param(i, c.Item2))])]);
        var cases = new (string, Node)[]
        {
            ("unique", RunTrees.Insert(5, "z", "dup")),
            ("notnull", Ins(RunItem.Table, ("id", 6L), ("name", null), ("rank", 1))),
            ("foreign", Ins("rs_child", ("id", 1L), ("parent", 12345L))),
            ("check", Ins("rs_chk", ("id", 1L), ("v", -1))),
        };
        foreach (var (label, tree) in cases)
        {
            var ctx = await Q.TryAsync(() => run.Db.ExecuteAsync(tree));
            var compiled = StatementCompiler.Compile(tree, run.Provider, StatementKind.Write);
            var ctx2 = await Q.TryAsync(() => run.Db.ExecuteAsync(compiled));
            await using var unit = await UnitOfWork.BeginAsync(run.Db);
            var inUnit = await Q.TryAsync(() => unit.ExecuteAsync(tree));
            var next = await Q.TryAsync(() => unit.ExecuteAsync(RunTrees.Delete("zzz")));
            Q.Log($"CONSTRAINT {engine} {label}: ctx={ctx.Outcome} stamp={ctx2.Outcome} unit={inUnit.Outcome}; next statement in unit after the violation: {next.Outcome.Split(':')[0]}");
        }
    }

    [SkippableTheory(DisplayName = "QA committed, disposed and parity")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Unit_states(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var stamped = StatementCompiler.Compile(RunTrees.Delete("zzz"), run.Provider, StatementKind.Write);
        var unit = await UnitOfWork.BeginAsync(run.Db);
        await unit.CommitAsync();
        var results = new List<string>();
        foreach (var (label, call) in new (string, Func<Task>)[]
        {
            ("exec node", () => unit.ExecuteAsync(RunTrees.Delete("zzz"))),
            ("exec stamp", () => unit.ExecuteAsync(stamped)),
            ("scalar node", () => unit.ScalarAsync<long>(RunTrees.Count("a"))),
            ("rows node", () => unit.RowsAsync(RunTrees.Select("a"), RunItem.Map)),
        })
        {
            var o = await Q.TryAsync(call);
            results.Add(label + "=" + o.Outcome.Split(':')[0]);
        }
        await unit.DisposeAsync();
        foreach (var (label, call) in new (string, Func<Task>)[]
        {
            ("exec node", () => unit.ExecuteAsync(RunTrees.Delete("zzz"))),
            ("exec stamp", () => unit.ExecuteAsync(stamped)),
            ("scalar node", () => unit.ScalarAsync<long>(RunTrees.Count("a"))),
        })
        {
            var o = await Q.TryAsync(call);
            results.Add("disposed " + label + "=" + o.Outcome.Split(':')[0]);
        }
        // null and tree-level argument refusals precede the unit state? (committed + null)
        var nul = await Q.TryAsync(() => unit.ExecuteAsync((Node)null!));
        results.Add("disposed+null=" + nul.Outcome.Split(':')[0]);
        Q.Log($"UNITSTATE {engine}: {string.Join("; ", results)}");
    }

    [SkippableTheory(DisplayName = "QA nulls inside nodes")]
    [InlineData("sqlite")]
    public async Task Null_elements(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        var cases = new (string, Func<Node>)[]
        {
            ("Group(null)", () => new Group(null!)),
            ("And(null,x)", () => new And(null!, new BoolLit(true))),
            ("Compare left null", () => new Compare(CompareOp.Equal, null!, new IntLit(1))),
            ("InList with null item", () => new InList(new ColumnRef("id"), NodeList.Create([new IntLit(1), null!]))),
            ("Select column null", () => new Select(NodeList.Create([null!]), Items)),
            ("Where term null", () => new Select([new IntLit(1)], Items, new Where(NodeList.Create([null!])))),
            ("Delete with null Where terms list", () => new Delete(Items, new Where(null!))),
            ("Select columns null list", () => new Select(null!, Items)),
            ("TableRef.Table null", () => new TableRef(null!)),
            ("ColumnRef.Column null", () => new ColumnRef(null!)),
            ("AliasRef null", () => new AliasRef(null!)),
            ("Param alias null ok", () => new Param(0, 1, null)),
            ("NamedParam null name", () => new NamedParam(null!, 1)),
            ("StringLit null", () => new StringLit(null!)),
            ("Aliased null alias", () => new Aliased(new ColumnRef("id"), null!)),
        };
        foreach (var (label, make) in cases)
        {
            Node tree;
            try { tree = new Select([make()], Items); } catch (Exception e) { Q.Log($"NULL {label}: build {e.GetType().Name}"); continue; }
            var node = await Q.TryAsync(() => run.Db.RowsAsync(tree, r => r.FieldCount));
            var compile = await Q.TryAsync(() => { _ = StatementCompiler.Compile(tree, run.Provider, StatementKind.Read); return Task.CompletedTask; });
            Q.Log($"NULL {label}: executor={node.Outcome.Split(':')[0]} {(node.Error is not null && !(node.Error is ArgumentException) ? node.Error.Message : "")} | existing Compile={compile.Outcome.Split(':')[0]}");
        }
    }
}
