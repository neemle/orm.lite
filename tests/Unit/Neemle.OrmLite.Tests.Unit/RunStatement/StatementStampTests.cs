using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// ORML-378 on doubles: what a compiled Statement is after the compiler stamped it. The parameters are a read-only copy that
/// nobody holds a writable list of, and a provider that is not one of the library's own compiles no runnable statement
/// whatever Id it reports, while the library's providers still do.
/// </summary>
public sealed class StatementStampTests
{
    public static TheoryData<string, string> Engines => new() { { "postgres", "context" }, { "postgres", "unit" }, { "sqlite", "context" } };

    private static ISqlProvider Of(string engine) => engine == "sqlite" ? SqliteProvider.Instance : PostgresProvider.Instance;

    [Theory(DisplayName = "ORML-378 the parameters of a compiled statement are a read-only copy: a cast cannot replace a value after the stamp")]
    [MemberData(nameof(Engines))]
    public async Task The_parameters_of_a_stamped_statement_cannot_be_changed(string engine, string where)
    {
        await using var open = await OpenTarget.OpenAsync(where, Of(engine));
        var statement = StatementCompiler.Compile(StatementTrees.Delete("a"), open.Provider, StatementKind.Write);

        Assert.IsNotType<List<StatementParameter>>(statement.Parameters);
        Assert.False(statement.Parameters is StatementParameter[]);
        var list = Assert.IsAssignableFrom<IList<StatementParameter>>(statement.Parameters);
        Assert.True(list.IsReadOnly);
        var replaced = new StatementParameter(list[0].Ordinal, list[0].Name, "b");
        Assert.Throws<NotSupportedException>(() => list[0] = replaced);
        Assert.Throws<NotSupportedException>(() => list.Add(replaced));
        Assert.Throws<NotSupportedException>(() => list.Clear());
        Assert.Throws<NotSupportedException>(() => list.RemoveAt(0));

        await open.Target.ExecuteAsync(statement);

        var seen = Assert.Single(open.Store.Commands);
        Assert.Equal("a", Assert.Single(seen.Values).Value);
    }

    [Fact(DisplayName = "ORML-378 a statement a Query compiles, and one a provider of a caller compiles, hold a read-only copy of the parameters too")]
    public async Task Every_compiled_statement_holds_a_read_only_copy()
    {
        await using var open = await OpenTarget.OpenAsync("context");
        var fromQuery = StatementItem.Query(open.Context).Where(i => i.Name == "a").CompileDelete();
        var foreign = StatementCompiler.Compile(StatementTrees.Delete("a"), new Impostor(PostgresProvider.Instance), StatementKind.Write);

        foreach (var statement in new[] { fromQuery, foreign })
        {
            Assert.NotEmpty(statement.Parameters);
            Assert.True(Assert.IsAssignableFrom<IList<StatementParameter>>(statement.Parameters).IsReadOnly);
        }
    }

    [Theory(DisplayName = "ORML-378 a provider that is not one of the library's own compiles a statement that does not run, whatever Id it reports; a library provider's does")]
    [InlineData("postgres", "context")]
    [InlineData("postgres", "unit")]
    [InlineData("sqlite", "context")]
    public async Task Only_a_provider_of_the_library_compiles_a_runnable_statement(string engine, string where)
    {
        await using var open = await OpenTarget.OpenAsync(where, Of(engine));
        var own = StatementCompiler.Compile(StatementTrees.Delete("a"), open.Provider, StatementKind.Write);
        var foreign = StatementCompiler.Compile(StatementTrees.Delete("a"), new Impostor(open.Provider), StatementKind.Write);

        Assert.Equal(own.Text, foreign.Text);
        var refusal = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(foreign));
        Assert.Equal("statement", refusal.ParamName);
        Assert.Empty(open.Store.Commands);
        await open.Target.ExecuteAsync(own);
        Assert.Single(open.Store.Commands);
    }

    [Fact(DisplayName = "ORML-378 a context whose provider is not one of the library's own refuses the Statement form, even of a library provider, and runs the Node form")]
    public async Task A_provider_of_a_caller_runs_the_node_form_only()
    {
        var store = new StatementDatabase();
        var provider = new Impostor(PostgresProvider.Instance);
        await using var context = store.Context(provider);
        var library = StatementCompiler.Compile(StatementTrees.Delete("a"), PostgresProvider.Instance, StatementKind.Write);

        var refusal = Sync.Throws<ArgumentException>(() => context.ExecuteAsync(library));

        Assert.Contains("not one", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(store.Commands);
        await context.ExecuteAsync(StatementTrees.Delete("a"));
        Assert.Single(store.Commands);
    }

    [Fact(DisplayName = "ORML-378 a Statement copied with with keeps no stamp and no lock mark, and equality ignores both")]
    public async Task A_copy_carries_neither_stamp_nor_mark()
    {
        await using var open = await OpenTarget.OpenAsync("context");
        var compiled = StatementCompiler.Compile(StatementTrees.Delete("a"), open.Provider, StatementKind.Write);
        var copy = compiled with { Text = compiled.Text };

        Assert.Equal(compiled, copy);
        Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(copy));
        await open.Target.ExecuteAsync(compiled);
        Assert.Single(open.Store.Commands);
    }

    /// <summary>A provider written by a caller: it renders as the library's provider does and reports its Id.</summary>
    private sealed class Impostor(ISqlProvider genuine) : ISqlProvider
    {
        public string Id => genuine.Id;

        public CapabilitySet Capabilities => genuine.Capabilities;

        public ISerializer CreateSerializer() => genuine.CreateSerializer();

        public Node Lower(Node tree) => genuine.Lower(tree);
    }
}
