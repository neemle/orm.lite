using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-381 keeps the order of DdlCompiler.Validate: a hand-built node with a bad argument is refused by an argument
// error that names the field before the capability refusal, and the runner's capability check of the provider it was
// given (which a forwarded planner would not make) comes after the planner has validated the arguments. Both still
// happen before a connection opens, a unit begins or a statement runs.
public sealed class MigrationRunnerArgumentOrderTests
{
    // States ObjectComment as None and forwards everything else, the Planner included.
    private sealed class NoComments(ISqlProvider inner) : ISqlProvider
    {
        public string Id => "no-comments";

        public CapabilitySet Capabilities => inner.Capabilities.With(Capability.ObjectComment, Support.None);

        public IMigrationPlanner? Planner => inner.Planner;

        public ISerializer CreateSerializer() => inner.CreateSerializer();

        public Node Lower(Node tree) => inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            Task.CompletedTask;
    }

    private static readonly SetComment EmptyText = new("docs", null, "");

    public static TheoryData<string, SetComment, string> Bad => new()
    {
        { "empty text", EmptyText, "Text" },
        { "a NUL in the text", new SetComment("docs", "title", "a\0b"), "Text" },
        { "no table name", new SetComment("", null, "x"), "Table" },
        { "an empty prior", new SetComment("docs", null, "x") { Prior = new PriorComment("") }, "Prior" },
    };

    [Theory(DisplayName = "a bad node is refused by an argument error naming the field on SQLite, where comments "
        + "are unsupported, before a connection")]
    [MemberData(nameof(Bad))]
    public async Task Apply_names_the_argument_before_the_capability(string why, SetComment node, string field)
    {
        var log = new DriverLog();

        var refusal = await Record.ExceptionAsync(() => MigrationRunner.ApplyAsync(
            new DriverSource("Data Source=fake", log), SqliteProvider.Instance, [node]));

        Assert.True(refusal is ArgumentException, why + ": " + refusal);
        Assert.Equal(field, ((ArgumentException)refusal!).ParamName);
        Assert.Equal(0, log.Opens);
    }

    [Fact(DisplayName = "a decorator that forwards a planner is refused a bad node by the argument error on apply")]
    public async Task A_forwarding_decorator_names_the_argument_on_apply()
    {
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<ArgumentException>(() => MigrationRunner.ApplyAsync(
            new DriverSource("Host=fake", log), new NoComments(PostgresProvider.Instance), [EmptyText]));

        Assert.Equal("Text", refusal.ParamName);
        Assert.Equal(0, log.Opens);
    }

    [Fact(DisplayName = "a decorator that forwards a planner is refused a bad node by the argument error on revert")]
    public async Task A_forwarding_decorator_names_the_argument_on_revert()
    {
        var log = new DriverLog();
        var migration = MigrationContribution.Of(
            "0100_docs", Reversibility.Reversible, [new DropTable("docs")], down: b => b.Add(EmptyText));

        var refusal = await Assert.ThrowsAsync<ArgumentException>(() => MigrationRunner.RevertAsync(
            new DriverSource("Host=fake", log), new NoComments(PostgresProvider.Instance), migration));

        Assert.Equal("Text", refusal.ParamName);
        Assert.Equal(0, log.Opens);
    }

    [Fact(DisplayName = "a decorator that forwards a planner is refused a bad node by the argument error on run, "
        + "before any statement of the unit")]
    public async Task A_forwarding_decorator_names_the_argument_on_run()
    {
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var migration = MigrationContribution.Of("0100_docs", Reversibility.Reversible, [EmptyText]);

        var refusal = await Assert.ThrowsAsync<ArgumentException>(() => MigrationRunner.RunAsync(
            source, new NoComments(PostgresProvider.Instance), [migration]));

        Assert.Equal("Text", refusal.ParamName);
        Assert.DoesNotContain(
            log.Lines, line => line.Contains("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a well-formed comment is still refused by capability on a decorator that forwards a planner, "
        + "before a connection")]
    public async Task A_good_node_is_still_held_to_the_capability()
    {
        var log = new DriverLog();

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => MigrationRunner.ApplyAsync(
            new DriverSource("Host=fake", log), new NoComments(PostgresProvider.Instance),
            [new SetComment("docs", null, "the documents")]));

        Assert.Equal(Capability.ObjectComment, refusal.Capability);
        Assert.Equal(0, log.Opens);
    }
}
