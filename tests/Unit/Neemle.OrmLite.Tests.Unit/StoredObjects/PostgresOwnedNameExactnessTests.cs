// §803 reviewer test of ORML-288 (FULL, round 2), admitted as written; the only edit is this header.
// Provenance: item ORML-288, pass FULL, round 2.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

public sealed class PostgresOwnedNameExactnessTests
{
    [Theory(DisplayName = "a trigger name that is not the owned identifier is not refused by the PostgreSQL planner")]
    [InlineData("ROW_HISTORY_U")]
    [InlineData("Row_History_u")]
    [InlineData("row_history_u ")]
    [InlineData(" row_history_u")]
    [InlineData("row_history_u​")]
    [InlineData("public.row_history_u")]
    public void Trigger_names_outside_the_identifier_are_not_refused(string name) =>
        Assert.Null(Record.Exception(() =>
            PostgresProvider.Instance.Planner.Validate([new DropTrigger("orders", name)])));

    [Theory(DisplayName = "a function name that is not the owned identifier is not refused by the PostgreSQL planner")]
    [InlineData("ROW_HISTORY_CAPTURE")]
    [InlineData("row_history_capture ")]
    [InlineData("public.row_history_capture")]
    public void Function_names_outside_the_identifier_are_not_refused(string name) =>
        Assert.Null(Record.Exception(() =>
            PostgresProvider.Instance.Planner.Validate([new DropFunction(name)])));
}
