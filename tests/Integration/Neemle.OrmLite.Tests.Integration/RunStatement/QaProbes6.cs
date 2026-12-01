using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// QA SCRATCH (never committed): parameter alias collisions.
public sealed class QaProbes6
{
    [SkippableTheory(DisplayName = "QA param alias collisions")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Alias_collisions(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 2, null), (3, "c", 3, null));
        Node Sel(Node w1, Node w2) => new Select([new ColumnRef("id")], new TableRef(RunItem.Table),
            new Where([new Compare(CompareOp.Equal, new ColumnRef("name"), w1), new Compare(CompareOp.Equal, new ColumnRef("rank"), w2)]));
        var cases = new (string, Node)[]
        {
            ("same alias, distinct values", Sel(new Param(0, "a", "k"), new Param(1, 1, "k"))),
            ("alias equals generated p0 of the other", Sel(new Param(0, "b", "p1"), new Param(1, 2))),
            ("alias p0 on ordinal 1, generated p0 on ordinal 0", Sel(new Param(0, "c"), new Param(1, 3, "p0"))),
            ("named param twice distinct values", Sel(new NamedParam("n", "a"), new NamedParam("n", 1))),
            ("named param equals param alias", Sel(new NamedParam("p0", "a"), new Param(0, 1))),
        };
        foreach (var (label, tree) in cases)
        {
            Statement? s = null;
            var c = await Q.TryAsync(() => { s = StatementCompiler.Compile(tree, run.Provider, StatementKind.Read); return Task.CompletedTask; });
            var o = await Q.TryAsync(async () =>
            {
                var rows = await run.Db.RowsAsync(tree, r => r.GetInt64(0));
                Q.Log($"ALIAS {engine} {label}: rows=[{string.Join(",", rows)}] text={s?.Text} params={string.Join(",", s?.Parameters.Select(p => p.Name + "=" + p.Value) ?? [])}");
            });
            if (!o.Outcome.StartsWith("RAN")) Q.Log($"ALIAS {engine} {label}: {o.Outcome} compile={c.Outcome.Split(':')[0]}");
        }
    }
}
