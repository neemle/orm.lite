using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// What the writer-pass tests that ran in the Unit tier on an in-memory SQLite (MemoryDatabase) need, moved with them to this
// tier (ORML-318): the margin of a pending wait (the bound is Waits.Within) and the three owned write sites of a typed statement (ORML-290); the row they read is UnitRow of Doubles.cs.
internal static class Wait
{
    // How long a call that must stay pending is watched for: a margin, not a synchronisation.
    internal static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(300);

    // Asserts the task is still pending after the margin (the callers whose completion would be synchronous assert
    // IsCompleted instead).
    internal static async Task StaysPending(Task task)
    {
        await Assert.ThrowsAsync<TimeoutException>(() => task.WaitAsync(Margin));
        Assert.False(task.IsCompleted);
    }
}

// A write-kind statement through RowsAsync, ScalarAsync and ExecuteAsync, each over the unit_rows table the writer-pass tests
// create. The trees delete the row named "n", so a run changes nothing the tests look at.
internal static class TypedWrites
{
    private static NodeList Named() => [new Compare(CompareOp.Equal, new ColumnRef("name"), new Param(0, "n"))];

    private static Delete Plain() => new(new TableRef("unit_rows"), new Where(Named()));

    private static Delete Returning() =>
        new(new TableRef("unit_rows"), new Where(Named()), new Returning([new ColumnRef("id")]));

    internal static Task Rows(OrmContext db, CancellationToken ct) => db.RowsAsync(Returning(), r => r.GetString(0), ct);

    internal static Task Scalar(OrmContext db, CancellationToken ct) => db.ScalarAsync<string>(Returning(), ct);

    internal static Task NonQuery(OrmContext db, CancellationToken ct) => db.ExecuteAsync(Plain(), ct);
}
