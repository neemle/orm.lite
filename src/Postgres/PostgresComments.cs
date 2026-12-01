using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

// The neutral comment op as the statement PostgreSQL stores a comment with. The library already writes that statement for
// its own markers (PgComment), so the one node and its one serializer routine are reused: the table and the column are
// quoted names, the text a string literal (a quote doubled, a backslash selecting the escape-string form), a removal NULL.
internal static class PostgresComments
{
    internal static Node Lower(SetComment node)
    {
        Node text = node.Text is null ? new NullLit() : new StringLit(node.Text);
        return node.Column is null
            ? new PgComment("TABLE", new TableRef(node.Table), null, text)
            : new PgComment("COLUMN", new ColumnRef(node.Column, new TableRef(node.Table)), null, text);
    }
}
