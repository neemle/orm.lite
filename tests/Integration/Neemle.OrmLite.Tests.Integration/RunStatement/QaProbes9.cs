using System.Reflection;
using Neemle.OrmLite.Nodes;
using Npgsql;
using Microsoft.Data.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// QA SCRATCH (never committed): round 3 re-verification of ORML-290 on head aa81eb47: L1 (words beside joins and the reserved
// word rule), L2 (a write anywhere in the tree), L5 (locks anywhere), L7 (token between rows), L8 (named null refusals), and
// the whole-tree kind over every slot of every data node.
public sealed class QaProbes9
{
    private static TableRef Items => new(RunItem.Table);

    private static Node Eq(Node l, Node r) => new Compare(CompareOp.Equal, l, r);

    private static Where Named(string name, int ordinal = 0) => new([Eq(new ColumnRef("name"), new Param(ordinal, name))]);

    private static (StatementKind? Kind, string? Refusal, bool NeedsPrimary) Inspect(Node tree)
    {
        var method = typeof(Node).Assembly.GetType("Neemle.OrmLite.StatementShape")!
            .GetMethod("Inspect", BindingFlags.NonPublic | BindingFlags.Static)!;
        var shape = method.Invoke(null, [tree])!;
        var type = shape.GetType();
        return ((StatementKind?)type.GetProperty("Kind")!.GetValue(shape), (string?)type.GetProperty("Refusal")!.GetValue(shape),
            (bool)type.GetProperty("NeedsPrimary")!.GetValue(shape)!);
    }

    private static bool PrimaryOnly(Statement statement) =>
        (bool)typeof(Statement).GetProperty("PrimaryOnly", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(statement)!;

    private static string? RunnableOn(Statement statement) =>
        (string?)typeof(Statement).GetProperty("RunnableOn", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(statement);

    private static async Task<string> StateAsync(RunDatabase run)
    {
        await using var connection = run.Raw();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = run.Engine == "sqlite"
            ? "SELECT (SELECT count(*) FROM rs_items) || ',' || (SELECT count(*) FROM sqlite_master)"
            : "SELECT (SELECT count(*) FROM rs_items) || ',' || (SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace)";
        return (string)(await command.ExecuteScalarAsync())!;
    }

    // ---------------------------------------------------------------- L1

    [SkippableTheory(DisplayName = "QA r3 L1 words beside joins are refused")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task L1_retest(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var before = await StateAsync(run);
        var trees = new (string Label, Node Tree)[]
        {
            ("INTO", new Select([new Aliased(new IntLit(1), "n")], null, null, null, null, null, null,
                [new AliasRef("INTO"), new TableRef("rs_made", null, true)])),
            ("into lower", new Select([new Aliased(new IntLit(1), "n")], null, null, null, null, null, null,
                [new AliasRef("into"), new TableRef("rs_made", null, true)])),
            ("pg_advisory_lock (290)", new Select([new IntLit(1)], null, null, null, null, null, null,
                [new ColumnRef("pg_advisory_lock", null, true), new Group(new IntLit(290))])),
            ("abs (-1)", new Select([new IntLit(1)], null, null, null, null, null, null,
                [new AliasRef("abs"), new Group(new IntLit(-1))])),
            ("null join", new Select([new IntLit(1)], null, null, null, null, null, null, NodeList.Create([null!]))),
            ("column in joins", new Select([new IntLit(1)], Items, null, null, null, null, null, [new ColumnRef("id")])),
            ("join then word", new Select([new IntLit(1)], new TableRef(RunItem.Table, "a"), null, null, null, null, null,
                [new InnerJoin(new TableRef(RunItem.Table, "b"), Eq(new IntLit(1), new IntLit(1))), new AliasRef("where")])),
        };
        foreach (var (label, tree) in trees)
        {
            var node = await Q.TryAsync(() => run.Db.RowsAsync(tree, r => r.FieldCount));
            Statement? stamped = null;
            var compile = await Q.TryAsync(() => { stamped = StatementCompiler.Compile(tree, run.Provider, StatementKind.Read); return Task.CompletedTask; });
            var viaStamp = stamped is null ? "nocompile" : (await Q.TryAsync(() => run.Db.RowsAsync(stamped, r => r.FieldCount))).Outcome.Split(':')[0].Split(' ')[0];
            var unit = await Q.TryAsync(async () =>
            {
                await using var u = await UnitOfWork.BeginAsync(run.Db);
                await u.RowsAsync(tree, r => r.FieldCount);
            });
            Q.Log($"R3 L1 {engine} [{label}]: node={node.Outcome} compile={compile.Outcome.Split(':')[0]} runnableOn={(stamped is null ? "-" : RunnableOn(stamped) ?? "null")} stamp={viaStamp} unit={unit.Outcome.Split(':')[0]}");
            Assert.True(node.Error is ArgumentException, $"{label}: node form {node.Outcome}");
            Assert.True(unit.Error is ArgumentException, $"{label}: unit form {unit.Outcome}");
            Assert.True(stamped is null || RunnableOn(stamped) is null, $"{label}: stamped runnable");
        }
        Assert.Equal(before, await StateAsync(run));
    }

    [SkippableFact(DisplayName = "QA r3 L1 positive control: library joins run")]
    public async Task L1_positive()
    {
        await using var run = await RunDatabase.OpenAsync("sqlite");
        await run.SeedAsync((1, "a", 1, null), (2, "b", 2, null));
        var tree = new Select([new ColumnRef("id", new AliasRef("a"))], new TableRef(RunItem.Table, "a"), null, null, null, null, null,
            [new InnerJoin(new TableRef(RunItem.Table, "b"), Eq(new ColumnRef("id", new AliasRef("a")), new ColumnRef("id", new AliasRef("b")))),
             new LeftJoin(new TableRef(RunItem.Table, "c"), Eq(new ColumnRef("id", new AliasRef("a")), new ColumnRef("id", new AliasRef("c"))))]);
        var rows = await run.Db.RowsAsync(tree, r => r.GetInt64(0));
        Assert.Equal(2, rows.Count);
    }

    // The keyword differential: a bare name that is not refused must behave exactly as an ordinary name does.
    private static readonly string[] SqliteWords = ("ABORT ACTION ADD AFTER ALL ALTER ALWAYS ANALYZE AND AS ASC ATTACH AUTOINCREMENT BEFORE BEGIN BETWEEN BY "
        + "CASCADE CASE CAST CHECK COLLATE COLUMN COMMIT CONFLICT CONSTRAINT CREATE CROSS CURRENT CURRENT_DATE CURRENT_TIME CURRENT_TIMESTAMP "
        + "DATABASE DEFAULT DEFERRABLE DEFERRED DELETE DESC DETACH DISTINCT DO DROP EACH ELSE END ESCAPE EXCEPT EXCLUDE EXCLUSIVE EXISTS EXPLAIN "
        + "FAIL FILTER FIRST FOLLOWING FOR FOREIGN FROM FULL GENERATED GLOB GROUP GROUPS HAVING IF IGNORE IMMEDIATE IN INDEX INDEXED INITIALLY "
        + "INNER INSERT INSTEAD INTERSECT INTO IS ISNULL JOIN KEY LAST LEFT LIKE LIMIT MATCH MATERIALIZED NATURAL NO NOT NOTHING NOTNULL NULL "
        + "NULLS OF OFFSET ON OR ORDER OTHERS OUTER OVER PARTITION PLAN PRAGMA PRECEDING PRIMARY QUERY RAISE RANGE RECURSIVE REFERENCES REGEXP "
        + "REINDEX RELEASE RENAME REPLACE RESTRICT RETURNING RIGHT ROLLBACK ROW ROWS SAVEPOINT SELECT SET TABLE TEMP TEMPORARY THEN TIES TO "
        + "TRANSACTION TRIGGER UNBOUNDED UNION UNIQUE UPDATE USING VACUUM VALUES VIEW VIRTUAL WHEN WHERE WINDOW WITH WITHOUT TRUE FALSE "
        + "ROWID OID sqlite_master sqlite_version random randomblob load_extension readfile writefile printf abs count coalesce").Split(' ');

    private static readonly string[] PgExtras =
    [
        "pg_sleep", "pg_advisory_lock", "pg_advisory_xact_lock", "pg_terminate_backend", "pg_read_file", "lo_import", "lo_export", "dblink",
        "version", "current_setting", "set_config", "nextval", "setval", "abs", "count", "coalesce", "tableoid", "ctid", "xmin", "oid",
        "txid_current", "pg_reload_conf", "pg_cancel_backend", "copy", "program",
    ];

    private static IEnumerable<(string Slot, Func<string, Node> Make, bool Write)> Slots()
    {
        yield return ("TableRef.Alias in From", w => new Select([new IntLit(1)], new TableRef(RunItem.Table, w)), false);
        yield return ("AliasRef as column", w => new Select([new AliasRef(w)], Items), false);
        yield return ("ColumnRef bare as column", w => new Select([new ColumnRef(w, null, true)], Items), false);
        yield return ("TableRef bare in From", w => new Select([new IntLit(1)], new TableRef(w, null, true)), false);
        yield return ("AliasRef in Where", w => new Select([new IntLit(1)], Items, new Where([Eq(new AliasRef(w), new IntLit(1))])), false);
        yield return ("AliasRef owner", w => new Select([new ColumnRef("id", new AliasRef(w))], Items), false);
        yield return ("AliasRef in OrderBy", w => new Select([new IntLit(1)], Items, null, new OrderBy([new OrderTerm(new AliasRef(w), false)])), false);
        yield return ("AliasRef in GroupBy", w => new Select([new IntLit(1)], Items, null, null, null, null, null, null, [new AliasRef(w)]), false);
        yield return ("AliasRef in Having", w => new Select([new IntLit(1)], Items, null, null, null, null, null, null, null, Eq(new AliasRef(w), new IntLit(1))), false);
        yield return ("InnerJoin alias", w => new Select([new IntLit(1)], new TableRef(RunItem.Table, "a"), null, null, null, null, null,
            [new InnerJoin(new TableRef(RunItem.Table, w), Eq(new IntLit(1), new IntLit(1)))]), false);
        yield return ("LeftJoin alias", w => new Select([new IntLit(1)], new TableRef(RunItem.Table, "a"), null, null, null, null, null,
            [new LeftJoin(new TableRef(RunItem.Table, w), Eq(new IntLit(1), new IntLit(1)))]), false);
        yield return ("InnerJoin bare table", w => new Select([new IntLit(1)], new TableRef(RunItem.Table, "a"), null, null, null, null, null,
            [new InnerJoin(new TableRef(w, null, true), Eq(new IntLit(1), new IntLit(1)))]), false);
        yield return ("From alias then join", w => new Select([new IntLit(1)], new TableRef(RunItem.Table, w), null, null, null, null, null,
            [new InnerJoin(new TableRef(RunItem.Table, "b"), Eq(new IntLit(1), new IntLit(1)))]), false);
        yield return ("Delete alias", w => new Delete(new TableRef(RunItem.Table, w), new Where([Eq(new IntLit(1), new IntLit(2))])), true);
        yield return ("Update alias", w => new Update(new TableRef(RunItem.Table, w), [new Assignment(new ColumnRef("rank"), new Param(0, 5))],
            new Where([Eq(new IntLit(1), new IntLit(2))])), true);
        yield return ("Insert alias", w => new Insert(new TableRef(RunItem.Table, w), [new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("rank")],
            [new ValuesRow([new Param(0, 5000L + Interlocked.Increment(ref _ids)), new Param(1, "q"), new Param(2, 1)])]), true);
        yield return ("Returning bare", w => new Delete(Items, new Where([Eq(new IntLit(1), new IntLit(2))]), new Returning([new ColumnRef(w, null, true)])), true);
        yield return ("Assignment bare target", w => new Update(Items, [new Assignment(new ColumnRef(w, null, true), new Param(0, 5))],
            new Where([Eq(new IntLit(1), new IntLit(2))])), true);
        yield return ("Conflict bare target", w => new Insert(Items, [new ColumnRef("id")], [new ValuesRow([new Param(0, 99999L)])],
            new Conflict([new ColumnRef(w, null, true)])), true);
    }

    private static int _ids;

    private static string Norm(string message, string word) =>
        System.Text.RegularExpressions.Regex.Replace(message.ToLowerInvariant(), "(?<![a-z0-9_])" + System.Text.RegularExpressions.Regex.Escape(word.ToLowerInvariant()) + "(?![a-z0-9_])", "W")
            .Replace("\r", " ").Replace("\n", " ");

    private static async Task<(string Class, string Sig)> RunSlotAsync(RunDatabase run, Node tree, bool write, string word)
    {
        try
        {
            if (write) await run.Db.ExecuteAsync(tree);
            else await run.Db.RowsAsync(tree, r => r.FieldCount);
            return ("RAN", "RAN");
        }
        catch (ArgumentException e) { return ("REFUSED", "REFUSED " + e.Message); }
        catch (PostgresException e) { return ("DBERR", "PG " + e.SqlState + " " + Norm(e.MessageText, word)); }
        catch (SqliteException e) { return ("DBERR", "SQLITE " + e.SqliteErrorCode + " " + Norm(e.Message, word)); }
        catch (ConstraintViolationException e) { return ("DBERR", "CONSTRAINT " + e.Kind); }
        catch (Exception e) { return ("OTHER", e.GetType().Name + " " + Norm(e.Message, word)); }
    }

    [SkippableTheory(DisplayName = "QA r3 L1 keyword differential")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task L1_keyword_differential(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 2, null));
        var words = new List<string>();
        if (engine == "sqlite") words.AddRange(SqliteWords);
        else
        {
            await using var c = run.Raw();
            await c.OpenAsync();
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT word, catcode FROM pg_get_keywords() ORDER BY word";
            var reservedSet = (System.Collections.Generic.HashSet<string>)typeof(Node).Assembly.GetType("Neemle.OrmLite.StatementShape")!
                .GetField("Reserved", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            var uncovered = new List<string>();
            await using (var rd = await cmd.ExecuteReaderAsync())
                while (await rd.ReadAsync())
                {
                    var w = rd.GetString(0);
                    words.Add(w);
                    var cat = rd.GetString(1);
                    if (cat is "R" or "T" && !reservedSet.Contains(w)) uncovered.Add(w + "/" + cat);
                }
            Q.Log($"R3 KW postgres reserved-or-type-func keywords not in the Reserved set: [{string.Join(", ", uncovered)}]");
            words.AddRange(PgExtras);
        }
        words = [.. words.Distinct(StringComparer.OrdinalIgnoreCase)];
        var baselineWord = "zzq";
        var diffs = new List<string>();
        var stateChanges = new List<string>();
        var counts = new Dictionary<string, (int Refused, int Ran, int Db, int Other)>();
        foreach (var (slot, make, write) in Slots())
        {
            var baseline = await RunSlotAsync(run, make(baselineWord), write, baselineWord);
            var stateBase = await StateAsync(run);
            Q.Log($"R3 KW {engine} slot [{slot}] baseline: {baseline.Sig}");
            int refused = 0, ran = 0, db = 0, other = 0;
            foreach (var word in words)
            {
                var pre = write ? await StateAsync(run) : stateBase;
                var (cls, sig) = await RunSlotAsync(run, make(word), write, word);
                if (cls == "REFUSED") { refused++; continue; }
                if (cls == "RAN") ran++; else if (cls == "DBERR") db++; else other++;
                var post = await StateAsync(run);
                if (!write && post != pre) stateChanges.Add($"{slot} / {word}: {pre} -> {post}");
                if (write && cls != "RAN" && post != pre) stateChanges.Add($"{slot} / {word}: {pre} -> {post}");
                if (sig != baseline.Sig && !(write && cls == "RAN" && baseline.Class == "RAN")) diffs.Add($"{slot} / {word}: [{sig}] vs baseline [{baseline.Sig}]");
            }
            counts[slot] = (refused, ran, db, other);
            Q.Log($"R3 KW {engine} slot [{slot}]: words={words.Count} refused={refused} ran={ran} dberr={db} other={other}");
        }
        foreach (var d in diffs) Q.Log("R3 KW-DIFF " + engine + " " + d);
        foreach (var s in stateChanges) Q.Log("R3 KW-STATE " + engine + " " + s);
        Q.Log($"R3 KW {engine} total diffs={diffs.Count} state changes={stateChanges.Count}");
        Assert.Empty(stateChanges);
        Assert.Empty(diffs);
    }

    // ---------------------------------------------------------------- L2

    private static Node CteTree(string variant, string name) => new Select([new ColumnRef("id")], new TableRef("d"), null, null, null, null, null, null, null, null,
        new With([new CommonTable("d", variant switch
        {
            "delete" => new Delete(Items, Named(name), new Returning([new ColumnRef("id")])),
            "update" => new Update(Items, [new Assignment(new ColumnRef("rank"), new Param(1, 99))], Named(name), new Returning([new ColumnRef("id")])),
            _ => new Insert(Items, [new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("rank")],
                [new ValuesRow([new Param(0, 7000L), new Param(1, name), new Param(2, 1)])], null, new Returning([new ColumnRef("id")])),
        })]));

    [SkippableTheory(DisplayName = "QA r3 L2 a write in a common table under a Select root")]
    [InlineData("delete")]
    [InlineData("update")]
    [InlineData("insert")]
    public async Task L2_retest(string variant)
    {
        await using var run = await RunDatabase.OpenAsync("postgres", replica: true);
        await run.SeedAsync((1, "p1", 1, null), (2, "p2", 1, null));
        await PostgresServer.ExecAsync(run.Replica!, "INSERT INTO rs_items VALUES (1, 'p1', 1, NULL), (2, 'p2', 1, NULL)");
        var primary0 = await run.CountAsync();
        var replica0 = await run.CountAsync(database: run.Replica!);
        string Sig() => $"{run.CountAsync().Result}/{run.CountAsync(database: run.Replica!).Result}/{run.CountAsync(where: "rank = 99").Result}/{run.CountAsync(database: run.Replica!, where: "rank = 99").Result}";
        var start = Sig();
        var tree = CteTree(variant, "p1");
        var shape = Inspect(tree);
        Q.Log($"R3 L2 {variant}: shape kind={shape.Kind} refusal={shape.Refusal} needsPrimary={shape.NeedsPrimary}");
        Assert.Equal(StatementKind.Write, shape.Kind);

        var reads = run.Db.ForReads();
        var viaRows = await Q.TryAsync(() => reads.RowsAsync(tree, r => r.GetInt64(0)));
        var viaScalar = await Q.TryAsync(() => reads.ScalarAsync<long>(tree));
        var viaExec = await Q.TryAsync(() => reads.ExecuteAsync(tree));
        Statement? asRead = null, asWrite = null;
        var cRead = await Q.TryAsync(() => { asRead = StatementCompiler.Compile(tree, run.Provider, StatementKind.Read); return Task.CompletedTask; });
        var cWrite = await Q.TryAsync(() => { asWrite = StatementCompiler.Compile(tree, run.Provider, StatementKind.Write); return Task.CompletedTask; });
        Q.Log($"R3 L2 {variant}: ForReads rows={viaRows.Outcome.Split(':')[0]} scalar={viaScalar.Outcome.Split(':')[0]} exec={viaExec.Outcome.Split(':')[0]} compileRead={cRead.Outcome.Split(':')[0]} runnableOn(read)={(asRead is null ? "-" : RunnableOn(asRead) ?? "null")} compileWrite={cWrite.Outcome.Split(':')[0]} runnableOn(write)={(asWrite is null ? "-" : RunnableOn(asWrite) ?? "null")}");
        Assert.True(viaRows.Error is InvalidOperationException, "ForReads rows " + viaRows.Outcome);
        Assert.True(viaScalar.Error is InvalidOperationException, "ForReads scalar " + viaScalar.Outcome);
        Assert.NotNull(viaExec.Error);
        Assert.True(asRead is null || RunnableOn(asRead) is null, "a compile for Read of a writing tree is stamped");
        Assert.NotNull(asWrite);
        Assert.NotNull(RunnableOn(asWrite!));
        var viaReadStamp = await Q.TryAsync(() => run.Db.RowsAsync(asRead ?? new Statement("SELECT 1", [], StatementKind.Read), r => r.FieldCount));
        Assert.True(viaReadStamp.Error is not null, "a Read compile of the writing tree ran: " + viaReadStamp.Outcome);
        var viaWriteStampOnReplica = await Q.TryAsync(() => reads.RowsAsync(asWrite!, r => r.GetInt64(0)));
        var viaWriteStampScalarReplica = await Q.TryAsync(() => reads.ScalarAsync<long>(asWrite!));
        Q.Log($"R3 L2 {variant}: ForReads with the Write stamp rows={viaWriteStampOnReplica.Outcome.Split(':')[0]} scalar={viaWriteStampScalarReplica.Outcome.Split(':')[0]}");
        Assert.True(viaWriteStampOnReplica.Error is InvalidOperationException);
        Assert.True(viaWriteStampScalarReplica.Error is InvalidOperationException);
        Assert.Equal(start, Sig());
        Assert.DoesNotContain(run.Sink.Statements, s => s.Kind == StatementKind.Write);

        // A unit sees it as a write and rolls it back.
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            var rows = await unit.RowsAsync(tree, r => r.GetInt64(0));
            Q.Log($"R3 L2 {variant}: in a unit rows={rows.Count} state inside={Sig()}");
            Assert.Single(rows);
        }
        Assert.Equal(start, Sig());

        // On the primary the statement runs, as a write.
        var before = run.Sink.Statements.Count;
        var ran = await run.Db.RowsAsync(tree, r => r.GetInt64(0));
        var events = run.Sink.Statements.Skip(before).ToList();
        Q.Log($"R3 L2 {variant}: primary rows={ran.Count} events kind=[{string.Join(",", events.Select(e => e.Kind))}] state={Sig()}");
        Assert.Single(ran);
        Assert.Contains(events, e => e.Kind == StatementKind.Write);
        Assert.NotEqual(start, Sig());
        Assert.Equal(replica0, await run.CountAsync(database: run.Replica!));
        _ = primary0;
    }

    [SkippableFact(DisplayName = "QA r3 L2 Scalar and Rows over a Delete root with a nested write keep the replica refusal")]
    public async Task L2_deep_slots()
    {
        await using var run = await RunDatabase.OpenAsync("postgres", replica: true);
        await run.SeedAsync((1, "p1", 1, null));
        await PostgresServer.ExecAsync(run.Replica!, "INSERT INTO rs_items VALUES (1, 'p1', 1, NULL)");
        var reads = run.Db.ForReads();
        Node DeleteCte() => new Delete(Items, Named("p1"), new Returning([new ColumnRef("id")]));
        Node Wrap(Node inner) => new Select([new ColumnRef("id")], new TableRef("d"), null, null, null, null, null, null, null, null,
            new With([new CommonTable("d", inner)]));
        var shapes = new (string Label, Node Tree)[]
        {
            ("exists", new Select([new IntLit(1)], Items, new Where([new Exists(new Select([new IntLit(1)], new TableRef("d"), null, null, null, null, null, null, null, null,
                new With([new CommonTable("d", DeleteCte())])))]))),
            ("scalar subquery", new Select([new ScalarSubquery(new Select([new ColumnRef("id")], new TableRef("d"), null, null, null, null, null, null, null, null,
                new With([new CommonTable("d", DeleteCte())])))], Items)),
            ("in subquery", new Select([new IntLit(1)], Items, new Where([new InSubquery(new ColumnRef("id"), new Select([new ColumnRef("id")], new TableRef("d"), null, null, null, null, null, null, null, null,
                new With([new CommonTable("d", DeleteCte())])))]))),
            ("cte of cte", Wrap(Wrap(DeleteCte()))),
            ("cte as exists in having", new Select([new IntLit(1)], Items, null, null, null, null, null, null, null,
                new Exists(new Select([new IntLit(1)], new TableRef("d"), null, null, null, null, null, null, null, null, new With([new CommonTable("d", DeleteCte())]))))),
            ("case when", new Select([new CaseWhen(new Exists(new Select([new IntLit(1)], new TableRef("d"), null, null, null, null, null, null, null, null,
                new With([new CommonTable("d", DeleteCte())]))), new IntLit(1), new IntLit(2))], Items)),
        };
        foreach (var (label, tree) in shapes)
        {
            var shape = Inspect(tree);
            var outcome = await Q.TryAsync(() => reads.RowsAsync(tree, r => r.FieldCount));
            Q.Log($"R3 L2 deep [{label}]: kind={shape.Kind} refusal={shape.Refusal} ForReads={outcome.Outcome.Split(':')[0]}");
            Assert.Equal(StatementKind.Write, shape.Kind);
            Assert.True(outcome.Error is InvalidOperationException, label + " " + outcome.Outcome);
        }
        Assert.Equal(1L, await run.CountAsync(database: run.Replica!));
        Assert.Equal(1L, await run.CountAsync());
    }

    // ---------------------------------------------------------------- L5

    [SkippableFact(DisplayName = "QA r3 L5 locks anywhere keep a ForReads context off the replica")]
    public async Task L5_retest()
    {
        await using var run = await RunDatabase.OpenAsync("postgres", replica: true);
        await run.SeedAsync((1, "p1", 1, null));
        await PostgresServer.ExecAsync(run.Replica!, "INSERT INTO rs_items VALUES (1, 'p1', 1, NULL)");
        var reads = run.Db.ForReads();
        Select Locked(string label = "") => new([new ColumnRef("id")], Items, Named("p1"), null, null, null, new RowLock(RowLockStrength.Update));
        Node InCte = new Select([new ColumnRef("id")], new TableRef("d"), null, null, null, null, null, null, null, null,
            new With([new CommonTable("d", Locked())]));
        Node InExists = new Select([new IntLit(1)], Items, new Where([new Exists(Locked())]));
        Node Advisory = new Select([new NamedLock(NamedLockKind.Exclusive, new IntLit(2900))]);
        Node AdvisoryDeep = new Select([new IntLit(1)], Items, new Where([Eq(new Group(new NamedLock(NamedLockKind.Shared, new IntLit(2901))), new IntLit(1))]));
        var trees = new (string Label, Node Tree)[]
        {
            ("for update", Locked()), ("lock in cte", InCte), ("lock in exists", InExists), ("advisory", Advisory), ("advisory deep", AdvisoryDeep),
            ("skip locked", new Select([new ColumnRef("id")], Items, null, null, null, null, new RowLock(RowLockStrength.Update, LockWait.SkipLocked))),
        };
        foreach (var (label, tree) in trees)
        {
            var shape = Inspect(tree);
            var node = await Q.TryAsync(() => reads.RowsAsync(tree, r => r.FieldCount));
            Statement? stamped = null;
            var compile = await Q.TryAsync(() => { stamped = StatementCompiler.Compile(tree, run.Provider, StatementKind.Read); return Task.CompletedTask; });
            var viaStamp = stamped is null ? (Outcome: "nostamp", Error: (Exception?)null) : await Q.TryAsync(() => reads.RowsAsync(stamped, r => r.FieldCount));
            Statement? copy = stamped is null ? null : stamped with { };
            var viaCopy = copy is null ? (Outcome: "nocopy", Error: (Exception?)null) : await Q.TryAsync(() => run.Db.RowsAsync(copy, r => r.FieldCount));
            var onPrimary = await Q.TryAsync(() => run.Db.RowsAsync(tree, r => r.FieldCount));
            var primaryStamp = stamped is null ? (Outcome: "nostamp", Error: (Exception?)null) : await Q.TryAsync(() => run.Db.RowsAsync(stamped, r => r.FieldCount));
            Q.Log($"R3 L5 [{label}]: needsPrimary={shape.NeedsPrimary} kind={shape.Kind} ForReads node={node.Outcome.Split(':')[0]} stamped.PrimaryOnly={(stamped is null ? "-" : PrimaryOnly(stamped))} ForReads stamp={viaStamp.Outcome.Split(':')[0]} with-copy on primary={viaCopy.Outcome.Split(':')[0]} primary node={onPrimary.Outcome.Split(':')[0]} primary stamp={primaryStamp.Outcome.Split(':')[0]}");
            Assert.True(shape.NeedsPrimary, label + " needsPrimary");
            Assert.True(node.Error is InvalidOperationException, label + " ForReads node " + node.Outcome);
            Assert.NotNull(stamped);
            Assert.True(PrimaryOnly(stamped!), label + " stamp PrimaryOnly");
            Assert.True(viaStamp.Error is InvalidOperationException, label + " ForReads stamp " + viaStamp.Outcome);
            Assert.True(viaCopy.Error is ArgumentException, label + " with copy " + viaCopy.Outcome);
            Assert.True(onPrimary.Error is null, label + " primary " + onPrimary.Outcome);
            Assert.True(primaryStamp.Error is null, label + " primary stamp " + primaryStamp.Outcome);
        }
        // A plain read runs on the replica and is not primary-only.
        var plain = await reads.RowsAsync(new Select([new ColumnRef("id")], Items), r => r.GetInt64(0));
        Assert.Single(plain);
        var plainStamp = StatementCompiler.Compile(new Select([new ColumnRef("id")], Items), run.Provider, StatementKind.Read);
        Assert.False(PrimaryOnly(plainStamp));
        // Query<T> ForUpdate output via a Statement on ForReads is refused as well.
        var q = RunItem.Query(run.Db).ForUpdate();
        var qStatement = q.CompileSelect();
        Q.Log($"R3 L5 Query<T>.ForUpdate().Compile(): PrimaryOnly={PrimaryOnly(qStatement)} runnableOn={RunnableOn(qStatement) ?? "null"} text=[{qStatement.Text}]");
        var viaQuery = await Q.TryAsync(() => reads.RowsAsync(qStatement, RunItem.Map));
        Q.Log($"R3 L5 Query<T>.ForUpdate statement on ForReads: {viaQuery.Outcome.Split(':')[0]}");
        Assert.True(viaQuery.Error is InvalidOperationException, "Query<T>.ForUpdate statement on ForReads " + viaQuery.Outcome);
    }

    // ---------------------------------------------------------------- L7

    [SkippableTheory(DisplayName = "QA r3 L7 the token is checked between rows")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task L7_retest(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync(Enumerable.Range(1, 40).Select(i => ((long)i, "n" + i, i, (string?)null)).ToArray());
        var all = RunTrees.Select("x");
        Node AllRows() => new Select([new ColumnRef("id")], Items, null, new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
        var stamped = StatementCompiler.Compile(AllRows(), run.Provider, StatementKind.Read);
        _ = all;
        async Task Check(string label, Func<CancellationToken, Func<System.Data.Common.DbDataReader, long>, Task> call)
        {
            using var cts = new CancellationTokenSource();
            var seen = 0;
            Exception? error = null;
            try
            {
                await call(cts.Token, r => { if (++seen == 3) cts.Cancel(); return r.GetInt64(0); });
            }
            catch (Exception e) { error = e; }
            Q.Log($"R3 L7 {engine} [{label}]: rowsRead={seen} error={error?.GetType().Name} tokenMatches={(error as OperationCanceledException)?.CancellationToken == cts.Token}");
            Assert.True(error is OperationCanceledException oce && oce.CancellationToken == cts.Token, label + " " + error);
            Assert.True(seen <= 4, label + " read " + seen);
            var after = await run.Db.RowsAsync(AllRows(), r => r.GetInt64(0));
            Assert.Equal(40, after.Count);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await run.Db.ExecuteAsync(new Delete(Items, new Where([Eq(new IntLit(1), new IntLit(2))])), timeout.Token);
        }
        await Check("context node", (ct, map) => run.Db.RowsAsync(AllRows(), map, ct));
        await Check("context statement", (ct, map) => run.Db.RowsAsync(stamped, map, ct));
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
        {
            using var cts = new CancellationTokenSource();
            var seen = 0;
            var error = await Record.ExceptionAsync(() => unit.RowsAsync(AllRows(), r => { if (++seen == 3) cts.Cancel(); return r.GetInt64(0); }, cts.Token));
            Q.Log($"R3 L7 {engine} [unit node]: rowsRead={seen} error={error?.GetType().Name} tokenMatches={(error as OperationCanceledException)?.CancellationToken == cts.Token}");
            Assert.True(error is OperationCanceledException oce && oce.CancellationToken == cts.Token, "unit " + error);
        }
        var final = await run.Db.RowsAsync(AllRows(), r => r.GetInt64(0));
        Assert.Equal(40, final.Count);
        // A pre-cancelled token: no command, OCE carrying the token, from every member.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        var before = run.Sink.Statements.Count;
        var e1 = await Record.ExceptionAsync(() => run.Db.RowsAsync(AllRows(), r => r.GetInt64(0), pre.Token));
        var e2 = await Record.ExceptionAsync(() => run.Db.ScalarAsync<long>(AllRows(), pre.Token));
        var e3 = await Record.ExceptionAsync(() => run.Db.ExecuteAsync(new Delete(Items, new Where([Eq(new IntLit(1), new IntLit(2))])), pre.Token));
        Q.Log($"R3 L7 {engine} pre-cancelled: {e1?.GetType().Name} {e2?.GetType().Name} {e3?.GetType().Name} events={run.Sink.Statements.Count - before}");
        Assert.All([e1, e2, e3], e => Assert.True(e is OperationCanceledException oce && oce.CancellationToken == pre.Token, e?.ToString()));
        // A map that throws leaves the context usable.
        var thrown = await Record.ExceptionAsync(() => run.Db.RowsAsync(AllRows(), r => r.GetInt64(0) == 5 ? throw new InvalidDataException("map") : r.GetInt64(0)));
        Assert.IsType<InvalidDataException>(thrown);
        Assert.Equal(40, (await run.Db.RowsAsync(AllRows(), r => r.GetInt64(0))).Count);
    }

    // ---------------------------------------------------------------- L8

    [SkippableTheory(DisplayName = "QA r3 L8 nulls inside nodes")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task L8_retest(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        var named = new (string, Func<Node>)[]
        {
            ("Group(null)", () => new Group(null!)),
            ("And(null,x)", () => new And(null!, new BoolLit(true))),
            ("And(x,null)", () => new And(new BoolLit(true), null!)),
            ("Or(null,x)", () => new Or(null!, new BoolLit(true))),
            ("Not(null)", () => new Not(null!)),
            ("Compare left null", () => new Compare(CompareOp.Equal, null!, new IntLit(1))),
            ("Compare right null", () => new Compare(CompareOp.Equal, new IntLit(1), null!)),
            ("InList with null item", () => new InList(new ColumnRef("id"), NodeList.Create([new IntLit(1), null!]))),
            ("InList null operand", () => new InList(null!, NodeList.Create([new IntLit(1)]))),
            ("Like null operand", () => new Like(null!, new StringLit("a"), '\\')),
            ("Cast null operand", () => new Cast(null!, CastType.Text)),
            ("CaseWhen null result", () => new CaseWhen(new BoolLit(true), null!)),
            ("IsNull null", () => new IsNull(null!)),
            ("TableRef.Table null bare", () => new ScalarSubquery(new Select([new IntLit(1)], new TableRef(null!, null, true)))),
            ("TableRef.Table null quoted", () => new ScalarSubquery(new Select([new IntLit(1)], new TableRef(null!)))),
            ("TableRef.Alias null is allowed", () => new IntLit(1)),
            ("ColumnRef.Column null", () => new ColumnRef(null!)),
            ("ColumnRef.Column null bare", () => new ColumnRef(null!, null, true)),
            ("AliasRef null", () => new AliasRef(null!)),
            ("NamedParam null name", () => new NamedParam(null!, 1)),
            ("Call args null item", () => new Call(Fn.Lower, NodeList.Create([null!]))),
        };
        var rest = new (string, Func<Node>)[]
        {
            ("StringLit null", () => new StringLit(null!)),
            ("Aliased null alias", () => new Aliased(new ColumnRef("id"), null!)),
            ("Aliased null operand", () => new Aliased(null!, "x")),
            ("Select column null", () => new ScalarSubquery(new Select(NodeList.Create([null!]), Items))),
            ("Select columns null list", () => new ScalarSubquery(new Select(null!, Items))),
            ("Star null qualifier ok", () => new Star(null)),
        };
        foreach (var (label, make) in named.Concat(rest))
        {
            Node tree;
            try { tree = new Select([make()], Items); }
            catch (Exception e) { Q.Log($"R3 L8 {engine} [{label}]: build {e.GetType().Name}"); continue; }
            var node = await Q.TryAsync(() => run.Db.RowsAsync(tree, r => r.FieldCount));
            Statement? s = null;
            var compile = await Q.TryAsync(() => { s = StatementCompiler.Compile(tree, run.Provider, StatementKind.Read); return Task.CompletedTask; });
            var unit = await Q.TryAsync(async () => { await using var u = await UnitOfWork.BeginAsync(run.Db); await u.RowsAsync(tree, r => r.FieldCount); });
            Q.Log($"R3 L8 {engine} [{label}]: node={node.Outcome} | compile={compile.Outcome} stamped={(s is null ? "-" : RunnableOn(s) ?? "null")} | unit={unit.Outcome.Split(':')[0]}");
            if (named.Any(n => n.Item1 == label) && label != "TableRef.Alias null is allowed")
            {
                Assert.True(node.Error is ArgumentException, label + " node " + node.Outcome);
                Assert.True(unit.Error is ArgumentException, label + " unit " + unit.Outcome);
                Assert.True(compile.Error is null || compile.Error is ArgumentException, label + " compile " + compile.Outcome);
            }
        }
    }

    // ---------------------------------------------------------------- the whole tree, every slot

    [Fact(DisplayName = "QA r3 kind and primary flag over every Node slot of every data node")]
    public void Every_slot_carries_the_tree_kind()
    {
        var dataNodes = Q.DataNodes();
        var missedWrite = new List<string>();
        var missedLock = new List<string>();
        var examined = 0;
        foreach (var type in dataNodes.Where(t => !t.IsAbstract).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            var ctor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
            if (ctor is null) continue;
            var ps = ctor.GetParameters();
            for (var i = 0; i < ps.Length; i++)
            {
                var pt = ps[i].ParameterType;
                var isList = pt == typeof(NodeList);
                var writeFits = isList || pt.IsAssignableFrom(typeof(Delete)) && typeof(Node).IsAssignableFrom(pt);
                var lockFits = isList || (typeof(Node).IsAssignableFrom(pt) && pt.IsAssignableFrom(typeof(NamedLock)));
                if (!writeFits && !lockFits) continue;
                foreach (var (sentinelName, make, check) in new (string, Func<Node>, int)[]
                {
                    ("Param", () => new Param(900, 1), 0),
                    ("Delete", () => new Delete(new TableRef("sentinel"), null, new Returning([new ColumnRef("id")])), 1),
                    ("NamedLock", () => new NamedLock(NamedLockKind.Exclusive, new IntLit(1)), 2),
                })
                {
                    if (check == 1 && !writeFits) continue;
                    if (check == 2 && !lockFits) continue;
                    object?[] args;
                    try
                    {
                        args = ps.Select((p, k) => k == i ? (isList ? (object)NodeList.Create([make()]) : make()) : Q.Make(p.ParameterType, 1)).ToArray();
                    }
                    catch { continue; }
                    Node inst;
                    try { inst = (Node)ctor.Invoke(args); } catch { continue; }
                    var tree = type == typeof(Select) ? inst : new Select([inst]);
                    var shape = Inspect(tree);
                    if (shape.Refusal is not null && check == 0) continue;
                    examined++;
                    if (check == 1 && shape.Kind != StatementKind.Write && shape.Refusal is null) missedWrite.Add($"{type.Name}.{ps[i].Name}");
                    if (check == 1 && shape.Kind != StatementKind.Write && shape.Refusal is not null) { /* refused earlier in the walk: fine */ }
                    if (check == 2 && !shape.NeedsPrimary && shape.Refusal is null) missedLock.Add($"{type.Name}.{ps[i].Name}");
                }
            }
        }
        Q.Log($"R3 WHOLE-TREE examined={examined} missed writes=[{string.Join(", ", missedWrite)}] missed locks=[{string.Join(", ", missedLock)}]");
        Assert.Empty(missedWrite);
        Assert.Empty(missedLock);
    }
}
