using System.Text;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// The names a migration operation creates, checked against the length the provider keeps. Dropping or
// comparing a name that already exists is not checked: a server that cut it once cuts it the same way again.
// A comment operation is an exception: it only addresses a table and a column that exist, but a server that
// cuts an over-long name would address another object that starts with the same bytes, so it is held to the limit.
// A constraint drop is the other (ORML-277): DROP CONSTRAINT is kind-blind, so the cut name would drop a primary key, unique or
// check constraint that starts with the same bytes, and every form of DropForeignKey and DropConstraint is held to the limit.
internal static class DeclaredIdentifiers
{
    internal static void Check(Node node, ISqlProvider provider)
    {
        if (provider.Capabilities.MaxIdentifierBytes is not { } limit) return;
        foreach (var (kind, name) in Declared(node))
        {
            var bytes = Encoding.UTF8.GetByteCount(name);
            if (bytes > limit) throw new IdentifierTooLongException(provider.Id, kind, name, bytes, limit);
        }
    }

    private static IEnumerable<(string Kind, string Name)> Declared(Node node) => node switch
    {
        CreateTable n => [("table", n.Table)],
        ColumnDef n => [("column", n.Column)],
        RenameColumn n => [("column", n.To)],
        RenameTable n => [("table", n.To)],
        CreateSequence n => [("sequence", n.Sequence)],
        ForeignKeyDef n => [("constraint", n.Constraint)],
        AddForeignKey n => [("constraint", n.Constraint)],
        DropConstraint n => [("constraint", n.Constraint)],
        DropForeignKey n => [("constraint", n.Constraint)],
        CreateIndex n => [("index", n.Index)],
        CreateView n => [("view", n.View)],
        SetComment { Column: null } n => [("table", n.Table)],
        SetComment { Column: { } column } n => [("table", n.Table), ("column", column)],
        _ => [],
    };
}
