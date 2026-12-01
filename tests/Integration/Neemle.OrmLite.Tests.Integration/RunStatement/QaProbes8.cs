using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// QA SCRATCH (never committed): confirm the section 803 L1 and L2 reports against 0aca098.
public sealed class QaProbes8
{
    [SkippableTheory(DisplayName = "QA L1 keywords through joins")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task L1_into_via_joins(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var tree = new Select([new Aliased(new IntLit(1), "n")], null, null, null, null, null, null,
            [new AliasRef("INTO"), new TableRef("rs_made", null, true)]);
        var text = StatementCompiler.Compile(tree, run.Provider, StatementKind.Read);
        var o = await Q.TryAsync(() => run.Db.RowsAsync(tree, r => r.FieldCount));
        await using var c = run.Raw(); await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = engine == "sqlite" ? "SELECT count(*) FROM sqlite_master WHERE name='rs_made'" : "SELECT count(*) FROM information_schema.tables WHERE table_name='rs_made'";
        var made = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        Q.Log($"L1 {engine}: text=[{text.Text}] stamped-runnable={(await Q.TryAsync(() => run.Db.RowsAsync(text, r => r.FieldCount))).Outcome.Split(':')[0]} run={o.Outcome.Split(':')[0]} table-created={made}");
    }

    [SkippableFact(DisplayName = "QA L2 data-modifying CTE under a Select root")]
    public async Task L2_cte_delete()
    {
        await using var run = await RunDatabase.OpenAsync("postgres", replica: true);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null));
        await PostgresServer.ExecAsync(run.Replica!, "INSERT INTO rs_items VALUES (1, 'a', 1, NULL), (2, 'b', 1, NULL)");
        Node Tree(string name) => new Select([new ColumnRef("id")], new TableRef("d"), null, null, null, null, null, null, null, null,
            new With([new CommonTable("d", new Delete(new TableRef(RunItem.Table),
                new Where([new Compare(CompareOp.Equal, new ColumnRef("name"), new Param(0, name))]), new Returning([new ColumnRef("id")])))]));
        var viaCtx = await run.Db.RowsAsync(Tree("a"), r => r.GetInt64(0));
        Q.Log($"L2 postgres context RowsAsync rows={viaCtx.Count}; primary rows left={await run.CountAsync()}");
        var viaReplica = await Q.TryAsync(() => run.Db.ForReads().RowsAsync(Tree("b"), r => r.GetInt64(0)));
        Q.Log($"L2 postgres ForReads RowsAsync: {viaReplica.Outcome.Split(':')[0]}; replica rows left={await run.CountAsync(database: run.Replica!)}");
        await using var unit = await UnitOfWork.BeginAsync(run.Db);
        var viaScalar = await Q.TryAsync(() => run.Db.ScalarAsync<long>(Tree("b")));
        Q.Log($"L2 postgres ScalarAsync: {viaScalar.Outcome.Split(':')[0]}; primary rows left={await run.CountAsync()}");
    }
}
