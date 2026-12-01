using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.Joins;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// The three owned write sites of a typed statement on a context (ORML-290): an update of the first author, as written
// by a tree, through ExecuteAsync, ScalarAsync (the update returns the key) and RowsAsync, each on the context's own
// connection after the SQLite writer gate.
internal static class TypedAuthorWrites
{
    private static Update Tree(bool returning) => new(
        new TableRef(JoinAuthorOrm.Descriptor.Table),
        [new Assignment(new ColumnRef("name"), new Param(0, "typed"))],
        new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new Param(1, OwnedWrites.Aster))]),
        returning ? new Returning([new ColumnRef("id")]) : null);

    internal static Task Rows(OrmContext db) => db.RowsAsync(Tree(true), r => r.GetGuid(0));

    internal static Task Scalar(OrmContext db) => db.ScalarAsync<Guid>(Tree(true));

    internal static Task NonQuery(OrmContext db) => db.ExecuteAsync(Tree(false));
}
