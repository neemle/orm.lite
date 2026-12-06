using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// Every declared name is also held to the text rule first (no NUL, no lone surrogate, ORML-399) on every provider,
// so Validate refuses what the SQL writer would refuse at Compile; the rest of this note is about the length only.
// The names a migration operation creates, checked against the length the provider keeps. Dropping or
// comparing a name that already exists is not checked: a server that cut it once cuts it the same way again.
// Two reference names are the exception (ORML-376): the source of a RenameTable and the name of a DropSequence are held
// to the limit too, since a server that cuts an over-long name addresses the object that starts with the same bytes.
// The other drop and reference names (DropTable, DropIndex, DropView, DropTrigger, DropFunction, the source column of a
// RenameColumn) stay unchecked.
// A comment operation is an exception: it only addresses a table and a column that exist, but a server that
// cuts an over-long name would address another object that starts with the same bytes, so it is held to the limit.
// A set-based data write is held to the limit too (ORML-284): it overwrites or deletes the rows it addresses.
// A constraint drop is the other (ORML-277): DROP CONSTRAINT is kind-blind, so the cut name would drop a primary key, unique or
// check constraint that starts with the same bytes, and every form of DropForeignKey and DropConstraint is held to the limit.
internal static class DeclaredIdentifiers
{
    internal static void Check(Node node, ISqlProvider provider)
    {
        foreach (var (kind, name) in Declared(node))
        {
            NameRules.Text(node.Name + "." + kind, name);
            NameRules.Length(provider, kind, name);
        }
    }

    // The names a tree refers to: the columns of a partial index's filter, every column a set-based data write assigns or reads
    // (ORML-284), and (ORML-285) the tables and aliases a select source names. A filter or a value only addresses objects
    // that exist, but a server that cuts an over-long name would address another object that starts with the same bytes, so
    // each is held to the limit like a comment.
    private static IEnumerable<(string Kind, string Name)> ColumnsUnder(Node? tree)
    {
        if (tree is null) yield break;
        if (tree is ColumnRef column) yield return ("column", column.Column);
        if (tree is TableRef table)
        {
            yield return ("table", table.Table);
            if (table.Alias is not null) yield return ("alias", table.Alias);
        }
        if (tree is AliasRef alias) yield return ("alias", alias.Alias);
        foreach (var child in tree.Children())
            foreach (var inner in ColumnsUnder(child))
                yield return inner;
    }

    private static IEnumerable<(string Kind, string Name)> Declared(Node node) => node switch
    {
        CreateTable n => [("table", n.Table)],
        ColumnDef n => [("column", n.Column)],
        RenameColumn n => [("column", n.To)],
        RenameTable n => [("table", n.To), ("table", n.From)],
        CreateSequence n => [("sequence", n.Sequence)],
        DropSequence n => [("sequence", n.Sequence)],
        ForeignKeyDef n => [("constraint", n.Constraint)],
        UniqueDef n => [("constraint", n.Constraint), .. n.Columns.OfType<ColumnRef>().Select(c => ("column", c.Column))],
        CheckDef n => [("constraint", n.Constraint), .. ColumnsUnder(n.Predicate)],
        AddForeignKey n => [("constraint", n.Constraint)],
        DropConstraint n => [("constraint", n.Constraint)],
        DropForeignKey n => [("constraint", n.Constraint)],
        CreateIndex n => [("index", n.Index), .. ColumnsUnder(n.Where)],
        CreateView n => [("view", n.View)],
        SetComment { Column: null } n => [("table", n.Table)],
        SetComment { Column: { } column } n => [("table", n.Table), ("column", column)],
        UpdateData n => [("table", n.Table), .. ColumnsUnder(n)],
        DeleteDataWhere n => [("table", n.Table), .. ColumnsUnder(n)],
        InsertSelect n => [("table", n.Table), .. ColumnsUnder(n)],
        _ => [],
    };
}
