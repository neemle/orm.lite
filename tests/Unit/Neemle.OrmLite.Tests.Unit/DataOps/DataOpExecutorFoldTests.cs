// Origin (803 provenance): (ORML-284, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.RunStatement;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 U7: SQLite reads a and A as one column. The refusal lives in the SQLite planner's Validate, so it guards
// migrations only; the same node run as a statement is sent to the engine ambiguous.
public sealed class DataOpExecutorFoldTests
{
    private static readonly Node Always = new BoolLit(true);

    private static Assignment Set(string column, Node value) => new(new ColumnRef(column), value);

    [Fact(DisplayName = "ORML-284 U7 the SQLite case-folded duplicate SET is refused on the executor path, not only in a migration")]
    public async Task The_fold_holds_on_the_executor_path()
    {
        await using var open = await OpenTarget.OpenAsync("context", SqliteProvider.Instance);
        open.Store.Answer(1);
        var node = new UpdateData("t", [Set("a", new IntLit(1)), Set("A", new IntLit(2))], Always);

        Exception? refused = null;
        try
        {
            await open.Target.ExecuteAsync(node);
        }
        catch (Exception error)
        {
            refused = error;
        }

        Assert.NotNull(refused);
        Assert.Empty(open.Store.Commands);
    }

    [Fact(DisplayName = "ORML-284 U7 a slot of the SET list that is not an assignment is refused by name, not skipped by the fold rule")]
    public void A_slot_that_is_not_an_assignment_is_refused()
    {
        var node = new UpdateData("t", [new ColumnRef("a"), new ColumnRef("A")], Always);

        Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate([node]));
        Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));
    }
}
