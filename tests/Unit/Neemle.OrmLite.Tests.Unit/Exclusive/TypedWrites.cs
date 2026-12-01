using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// The three owned write sites of a typed statement on a context (ORML-290): a write-kind statement through RowsAsync,
// ScalarAsync and ExecuteAsync, each over the unit_rows table the Exclusive unit tests create. The trees delete the row
// named "n", so a run changes nothing the tests look at.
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
