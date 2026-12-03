// Origin (803 provenance): (ORML-284, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.RunStatement;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 U7: the PostgreSQL 63-byte rule is stated for these two ops without qualification, but it is attached to
// the migration compile path only. Both nodes are runnable roots of the typed executor (StatementShape.RunnableRoot).
public sealed class DataOpExecutorLimitTests
{
    private static readonly Node Always = new BoolLit(true);

    private static string Long(int bytes) => new('x', bytes);

    private static string Wide(int chars) => new('é', chars);

    private static Assignment Set(string column, Node value) => new(new ColumnRef(column), value);

    public static TheoryData<string, Node> Over() => new()
    {
        { "the table of an update", new UpdateData(Long(64), [Set("a", new IntLit(1))], Always) },
        { "the table of a delete", new DeleteDataWhere(Wide(32), Always) },
        { "a SET column", new UpdateData("t", [Set("a", new IntLit(1)), Set(Long(64), new IntLit(1))], Always) },
        { "a column read in a SET value", new UpdateData("t", [Set("a", new ColumnRef(Wide(32)))], Always) },
        { "a column read in the filter of an update", new UpdateData("t", [Set("a", new IntLit(1))], new IsNull(new ColumnRef(Wide(32)))) },
        { "a column read deep in the filter of a delete", new DeleteDataWhere("t", new Not(new Or(new IsNull(new ColumnRef("a")), new IsNull(new ColumnRef(Wide(32)))))) },
    };

    [Theory(DisplayName = "ORML-284 U7 a name over the PostgreSQL limit is refused on the executor path too, before any command")]
    [MemberData(nameof(Over))]
    public async Task The_limit_holds_on_the_executor_path(string what, Node tree)
    {
        await using var open = await OpenTarget.OpenAsync("context", PostgresProvider.Instance);
        open.Store.Answer(1);

        var refusal = Sync.Throws<IdentifierTooLongException>(() => open.Target.ExecuteAsync(tree));

        Assert.Equal(("postgres", 63), (refusal.Provider, refusal.Limit));
        Assert.True(what.Length > 0);
        Assert.Empty(open.Store.Commands);
    }
}
