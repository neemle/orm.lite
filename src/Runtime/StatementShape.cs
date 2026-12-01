#nullable enable
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// What a typed statement may be (ORML-290). ONE allow-list of the roots that run, each with the kind it has, and the
// guard for text a tree would carry into the statement as written. A root nobody classified is refused, so a node added
// later is not run until a line here says what it is; the data nodes of a later migration builder add one arm each.
internal static class StatementShape
{
    // The kind of a root that runs, or null for any other root (a schema change, a script, a lock, a bare expression).
    internal static StatementKind? KindOf(Node root) => root switch
    {
        Select => StatementKind.Read,
        Insert or Update or Delete or InsertData or DeleteData => StatementKind.Write,
        _ => null,
    };

    internal static ArgumentException NotData(Node root) =>
        new(root.Name + " is not a data statement; schema changes belong in a migration", "statement");

    // The first thing in the tree that would reach the statement as text, or null: the nodes written as they are, and
    // the names the serializer writes without quoting that are not a plain name.
    internal static string? VerbatimText(Node tree)
    {
        var own = Own(tree);
        if (own is not null) return own;
        foreach (var child in tree.Children())
        {
            var inner = VerbatimText(child);
            if (inner is not null) return inner;
        }
        return null;
    }

    // True when a statement built from this tree may run: a runnable root of the kind asked for, and no text in it.
    internal static bool Runs(Node tree, StatementKind kind) => KindOf(tree) == kind && VerbatimText(tree) is null;

    private static string? Own(Node node) => node switch
    {
        RawSql or BareLit => node.Name + " is written as it stands, and a typed statement carries no text",
        AliasRef alias when !IsPlainName(alias.Alias) => "AliasRef.Alias is not a plain name",
        TableRef table when table.Alias is { } alias && !IsPlainName(alias) => "TableRef.Alias is not a plain name",
        TableRef { Bare: true } table when !IsPlainName(table.Table) => "TableRef.Table is not a plain name",
        ColumnRef { Bare: true } column when !IsPlainName(column.Column) => "ColumnRef.Column is not a plain name",
        _ => null,
    };

    private static bool IsPlainName(string name)
    {
        if (name.Length == 0 || char.IsAsciiDigit(name[0])) return false;
        foreach (var c in name)
            if (!(char.IsAsciiLetter(c) || char.IsAsciiDigit(c) || c == '_')) return false;
        return true;
    }
}
