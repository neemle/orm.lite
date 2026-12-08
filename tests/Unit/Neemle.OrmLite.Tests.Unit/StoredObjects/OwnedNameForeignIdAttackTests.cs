// §803 reviewer test of ORML-434 (FULL, round 1, F10-B1), admitted as written; the only edit is this header.
// Provenance: item ORML-434, pass FULL, round 1. A wrapper that reports the id of the OTHER shipped provider while it
// forwards this provider's serializer must be held to the names of both dialects; before the union the id rule
// replaced the serializer rule, so the wrapper was held to the wrong dialect's names only. Mutation named: drop the
// serializer arm of OwnedObjects.RuleFor. Red on origin/main ed3ec0e0, green with the union rule.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-434: the owned-name rule follows the serializer. A wrapper that reports the id of the OTHER shipped provider
// resolves the rule registered under that id and never asks the serializer it forwards, so it is held to another
// dialect's names while rendering this one's.
public sealed class OwnedNameForeignIdAttackTests
{
    // Forwards the wrapped provider's serializer, capabilities and lowering, reports another id, and hands out no
    // planner, so MigrationRunner validates with StatementPlanner against the wrapper itself.
    private sealed class Wrapper(ISqlProvider inner, string id) : ISqlProvider
    {
        public string Id => id;

        public CapabilitySet Capabilities => inner.Capabilities;

        public ISerializer CreateSerializer() => inner.CreateSerializer();

        public Node Lower(Node tree) => inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            Task.CompletedTask;
    }

    private static Wrapper OverTheOtherShippedDialect(string foreignId) =>
        new(foreignId == SqliteProvider.Instance.Id ? PostgresProvider.Instance : SqliteProvider.Instance, foreignId);

    private static string OwnedName(Node node) => node switch
    {
        DropFunction function => function.Function,
        DropTrigger trigger => trigger.Trigger,
        _ => throw new ArgumentOutOfRangeException(nameof(node)),
    };

    public static TheoryData<string, Node, string> OwnedByTheForwardedSerializer() => new()
    {
        { SqliteProvider.Instance.Id, new DropFunction("row_history_capture"), "function" },
        { SqliteProvider.Instance.Id, new DropTrigger("orders", "row_history_u"), "trigger" },
        { SqliteProvider.Instance.Id, new DropTrigger("orders", "row_history_d", false), "trigger" },
        { PostgresProvider.Instance.Id, new DropTrigger("orders", "orm_history_orders_u"), "trigger" },
    };

    [Theory(DisplayName = "a wrapper reporting the other shipped provider's id is still held to the names of the serializer it forwards")]
    [MemberData(nameof(OwnedByTheForwardedSerializer))]
    public void The_serializer_rule_is_not_replaced_by_a_foreign_id(string foreignId, Node drop, string kind)
    {
        var refusal = Assert.Throws<LibraryOwnedObjectException>(() =>
            DdlCompiler.Validate(drop, OverTheOtherShippedDialect(foreignId)));

        Assert.Equal((foreignId, kind, OwnedName(drop)), (refusal.Provider, refusal.Kind, refusal.Name));
    }

    [Fact(DisplayName = "through the runner the same wrapper drops the capture function of the provider whose serializer it forwards")]
    public async Task The_capture_function_reaches_the_driver()
    {
        var log = new DriverLog();
        await using var source = new DriverSource("Host=fake", log);
        var wrapper = new Wrapper(PostgresProvider.Instance, SqliteProvider.Instance.Id);

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() =>
            MigrationRunner.ApplyAsync(source, wrapper, [new DropFunction(RowHistoryDdl.FunctionName)]));

        Assert.Equal((SqliteProvider.Instance.Id, "function", RowHistoryDdl.FunctionName),
            (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.DoesNotContain(log.Commands, command => command.Contains("DROP FUNCTION", StringComparison.Ordinal));
    }
}
