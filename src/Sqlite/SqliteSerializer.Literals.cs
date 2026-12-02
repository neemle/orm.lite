using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteSerializer
{
    // The exact decimal text, quoted, as an exact-decimal BareLit is written: it compares as a number against a decimal column.
    public override void Visit(DecimalLit node) => W.Str(node.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public override void Visit(BareLit node)
    {
        if (node.ExactDecimal) W.Str(node.Text);
        else base.Visit(node);
    }
}
