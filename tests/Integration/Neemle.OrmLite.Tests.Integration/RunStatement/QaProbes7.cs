using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// QA SCRATCH (never committed): what the diagnostics event holds for a secret in a param, a literal, a unit and a refused call.
public sealed class QaProbes7
{
    [SkippableTheory(DisplayName = "QA redaction")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Redaction(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null));
        var secret = "Bearer abcdefghijklmnopqrstuvwxyz0123456789";
        Node Upd(Node value) => new Update(new TableRef(RunItem.Table), [new Assignment(new ColumnRef("code"), value)],
            new Where([new Compare(CompareOp.Equal, new ColumnRef("name"), new Param(1, "a"))]));
        await run.Db.ExecuteAsync(Upd(new Param(0, secret)));
        await using (var unit = await UnitOfWork.BeginAsync(run.Db)) await unit.ExecuteAsync(Upd(new Param(0, secret)));
        await run.Db.ExecuteAsync(StatementCompiler.Compile(Upd(new Param(0, secret, "secretval")), run.Provider, StatementKind.Write));
        await run.Db.ExecuteAsync(Upd(new StringLit(secret)));
        var events = run.Sink.Statements;
        foreach (var e in events)
            Q.Log($"REDACT {engine} kind={e.Kind} text=[{e.Text[..Math.Min(90, e.Text.Length)]}] params=[{string.Join(",", (e.Parameters ?? []).Select(p => p.Name + "=" + p.Value))}] error={e.Error?.GetType().Name}");
        Q.Log($"REDACT {engine} events={events.Count}");
    }
}
