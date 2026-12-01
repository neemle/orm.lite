using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// QA SCRATCH (never committed): ForReads on a real replica.
public sealed class QaProbes5
{
    [SkippableFact(DisplayName = "QA ForReads real replica")]
    public async Task For_reads()
    {
        await using var run = await RunDatabase.OpenAsync("postgres", replica: true);
        await run.SeedAsync((1, "primary", 1, null));
        await PostgresServer.ExecAsync(run.Replica!, "INSERT INTO rs_items VALUES (2, 'replica', 1, NULL)");
        var reads = run.Db.ForReads();
        var del = RunTrees.Delete("replica");
        var delRet = RunTrees.DeleteReturning("replica");
        var upd = RunTrees.Update("replica", 9);
        var ins = RunTrees.Insert(77, "x", null);
        var outcomes = new List<string>();
        foreach (var (label, call) in new (string, Func<Task>)[]
        {
            ("exec delete node", () => reads.ExecuteAsync(del)),
            ("exec delete stamp", () => reads.ExecuteAsync(StatementCompiler.Compile(del, run.Provider, StatementKind.Write))),
            ("exec update", () => reads.ExecuteAsync(upd)),
            ("exec insert", () => reads.ExecuteAsync(ins)),
            ("scalar delete returning node", () => reads.ScalarAsync<long>(delRet)),
            ("rows delete returning stamp", () => reads.RowsAsync(StatementCompiler.Compile(delRet, run.Provider, StatementKind.Write), r => r.GetInt64(0))),
            ("rows insert returning", () => reads.RowsAsync(RunTrees.InsertReturning(78, "y"), r => r.GetInt64(0))),
        })
        {
            var o = await Q.TryAsync(call);
            outcomes.Add(label + "=" + o.Outcome.Split(':')[0]);
            Assert.True(o.Outcome.StartsWith("INVALIDOP"), label + " " + o.Outcome);
        }
        var readOnReplica = await reads.RowsAsync(RunTrees.Select("replica"), RunItem.Map);
        var readOnPrimaryName = await reads.RowsAsync(RunTrees.Select("primary"), RunItem.Map);
        Q.Log($"FORREADS {string.Join("; ", outcomes)}; read of replica row={readOnReplica.Count}, of primary-only row on replica={readOnPrimaryName.Count}");
        Assert.Single(readOnReplica);
        Assert.Empty(readOnPrimaryName);
        Assert.Equal(1L, await run.CountAsync(database: run.Replica!, where: "name = 'replica'"));
        Assert.Equal(1L, await run.CountAsync(where: "name = 'primary'"));
        var unit = await Q.TryAsync(async () => { await using var u = await UnitOfWork.BeginAsync(reads); });
        Q.Log($"FORREADS UnitOfWork.BeginAsync on a ForReads context: {unit.Outcome.Split(':')[0]}");
        Assert.DoesNotContain(run.Sink.Statements, s => s.Kind == StatementKind.Write);
    }
}
