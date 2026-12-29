using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal static class DeclaredIdentifiers
{
    private static IEnumerable<(string Kind, string Name)> Optional(string kind, string? name) =>
        name is null ? [] : [(kind, name)];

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

    internal static IEnumerable<(string Kind, string Name)> Declared(Node node) => node switch
    {
        CreateTable n => [("table", n.Table)],
        ColumnDef n => [("column", n.Column)],
        RenameColumn n => [("column", n.To), ("table", n.Table), ("column", n.From)],
        RenameTable n => [("table", n.To), ("table", n.From)],
        CreateSequence n => [("sequence", n.Sequence)],
        DropSequence n => [("sequence", n.Sequence)],
        ForeignKeyDef n => [("constraint", n.Constraint), ("table", n.ReferencedTable)],
        UniqueDef n => [("constraint", n.Constraint), .. n.Columns.OfType<ColumnRef>().Select(c => ("column", c.Column))],
        CheckDef n => [("constraint", n.Constraint), .. ColumnsUnder(n.Predicate)],
        AddForeignKey n => [("constraint", n.Constraint), ("table", n.Table), ("table", n.ReferencedTable)],
        ConvertForeignKeyAction n => [("table", n.Table), ("table", n.ReferencedTable), ("constraint", n.Constraint)],
        ConvertToLiveOnlyIndex n =>
            [("table", n.Table), ("column", n.SoftColumn), ("index", n.TotalIndex), ("index", n.LiveIndex)],
        SoftDeleteColumn n => [("table", n.Table)],
        SoftTrashBranch n =>
        [
            ("table", n.Table), ("column", n.KeyColumn), .. Optional("column", n.LabelColumn),
            ("column", n.SoftColumn), .. Optional("column", n.ProjectColumn),
        ],
        NextValue n => [("sequence", n.Sequence)],
        DropConstraint n => [("constraint", n.Constraint), ("table", n.Table)],
        DropForeignKey n => [("constraint", n.Constraint), ("table", n.Table)],
        CreateIndex n => [("index", n.Index), ("table", n.Table), .. ColumnsUnder(n.Where)],
        CreateView n => [("view", n.View)],
        SetComment { Column: null } n => [("table", n.Table)],
        SetComment { Column: { } column } n => [("table", n.Table), ("column", column)],
        UpdateData n => [("table", n.Table), .. ColumnsUnder(n)],
        DeleteDataWhere n => [("table", n.Table), .. ColumnsUnder(n)],
        InsertSelect n => [("table", n.Table), .. ColumnsUnder(n)],
        DropTable n => [("table", n.Table)],
        AddColumn n => [("table", n.Table)],
        DropColumn n => [("table", n.Table), ("column", n.Column)],
        DropIndex n => [("index", n.Index)],
        DropView n => [("view", n.View)],
        AddConstraint n => [("table", n.Table)],
        DropTrigger n => [("table", n.Table), ("trigger", n.Trigger)],
        DropFunction n => [("function", n.Function)],
        AlterColumn n => [("table", n.Table), ("column", n.Column)],
        _ => [],
    };
}
