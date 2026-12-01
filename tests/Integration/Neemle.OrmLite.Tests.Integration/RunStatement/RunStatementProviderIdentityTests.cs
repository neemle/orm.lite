using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

/// <summary>
/// ORML-378 on real SQLite and PostgreSQL: a provider written by a caller that reports the Id of the context's provider
/// compiles a Statement the context does not run (nothing is deleted, no command is made), a Statement of the library's
/// provider still runs, and the values of a compiled statement cannot be replaced after the stamp.
/// </summary>
public sealed class RunStatementProviderIdentityTests
{
    [SkippableTheory(DisplayName = "ORML-378 a Statement that a provider of a caller wrote with the Id of the engine runs nowhere: no row is deleted and no command is made")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_statement_of_a_provider_of_a_caller_does_not_run(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null));
        var impostor = new DeletesEverything(run.Provider);
        var foreign = StatementCompiler.Compile(RunTrees.Delete("a"), impostor, StatementKind.Write);

        Assert.Contains("DELETE", foreign.Text, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => { _ = run.Db.ExecuteAsync(foreign); });
        await using (var unit = await UnitOfWork.BeginAsync(run.Db))
            Assert.Throws<ArgumentException>(() => { _ = unit.ExecuteAsync(foreign); });
        Assert.Empty(run.Sink.Statements);
        Assert.Equal(2, await run.CountAsync());

        var own = StatementCompiler.Compile(RunTrees.Delete("a"), run.Provider, StatementKind.Write);
        Assert.Equal(1, await run.Db.ExecuteAsync(own));
        Assert.Equal(1, await run.CountAsync());
    }

    [SkippableTheory(DisplayName = "ORML-378 the values of a stamped statement are a read-only copy: a cast cannot replace a value, and the statement runs with the one it was compiled with")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_stamped_value_cannot_be_replaced(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "a", 1, null), (2, "b", 1, null));
        var statements = new[]
        {
            StatementCompiler.Compile(RunTrees.Delete("a"), run.Provider, StatementKind.Write),
            RunItem.Query(run.Db).Where(i => i.Name == "a").CompileDelete(),
        };

        foreach (var statement in statements)
        {
            var list = Assert.IsAssignableFrom<IList<StatementParameter>>(statement.Parameters);
            Assert.Throws<NotSupportedException>(() => list[0] = new StatementParameter(list[0].Ordinal, list[0].Name, "b"));
        }

        Assert.Equal(1, await run.Db.ExecuteAsync(statements[0]));
        Assert.Equal(1, await run.CountAsync("name = 'b'"));
        Assert.Equal(0, await run.Db.ExecuteAsync(statements[1]));
    }

    /// <summary>A provider written by a caller: the Id of the engine, and the text of its own for every tree.</summary>
    private sealed class DeletesEverything(ISqlProvider genuine) : ISqlProvider
    {
        public string Id => genuine.Id;

        public CapabilitySet Capabilities => genuine.Capabilities;

        public ISerializer CreateSerializer() => new Everything();

        private sealed class Everything : ISerializer
        {
            public SerializedStatement Serialize(Node root) => new("DELETE FROM " + RunItem.Table, []);

            public string Fragment(Node node) => string.Empty;
        }
    }
}
