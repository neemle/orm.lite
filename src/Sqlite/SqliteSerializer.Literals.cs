using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteSerializer
{
    // How many nodes that carry a decimal literal are being written around the node at hand. Below such a node every JSON
    // member read in Number order is written as the exact text of the number, not as a double (see Visit(Comparable)), at any
    // depth: a function of a function of a read is exact too.
    private int _decimalDepth;

    public override void Visit(BareLit node)
    {
        if (node.ExactDecimal) W.Str(node.Text);
        else base.Visit(node);
    }

    // A decimal literal is written as its exact text. SQLite compares a text with a number as unequal kinds (every number is
    // less than any text) unless a column's affinity converts one of them, so a comparison that carries a decimal literal is
    // written over the text of both sides under the decimal collation, which orders the texts as the numbers they spell:
    // the answer is the one of PostgreSQL whenever the other side is a number (a decimal column, an integer, a function over
    // numbers, a JSON number read); a text operand is outside that scope, PostgreSQL refuses it and this falls back to text order.
    public override void Visit(DecimalLit node) => W.Str(node.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public override void Visit(Compare node)
    {
        if (!CarriesDecimal(node.Left) && !CarriesDecimal(node.Right))
        {
            base.Visit(node);
            return;
        }
        _decimalDepth++;
        try
        {
            WriteAsText(node.Left);
            W.Atom(SqliteDecimal.CollateKeyword).Atom(SqliteDecimal.Collation);
            W.Atom(OperatorOf(node.Op));
            WriteAsText(node.Right);
        }
        finally
        {
            _decimalDepth--;
        }
    }

    public override void Visit(InList node)
    {
        if (!CarriesDecimal(node.Operand) && !AnyCarriesDecimal(node.Items))
        {
            base.Visit(node);
            return;
        }
        _decimalDepth++;
        try
        {
            WriteAsText(node.Operand);
            W.Atom(SqliteDecimal.CollateKeyword).Atom(SqliteDecimal.Collation);
            W.Kw(Kw.In).Open();
            for (var i = 0; i < node.Items.Count; i++)
            {
                if (i > 0) W.Comma();
                WriteAsText(node.Items[i]);
            }
            W.Close();
        }
        finally
        {
            _decimalDepth--;
        }
    }

    // A function with a decimal literal among its arguments, at any depth, reads every JSON number below it exactly, wherever
    // the function stands (inside a comparison the comparison has already said so).
    public override void Visit(Call node)
    {
        if (_decimalDepth > 0 || !CarriesDecimal(node))
        {
            base.Visit(node);
            return;
        }
        _decimalDepth++;
        try
        {
            base.Visit(node);
        }
        finally
        {
            _decimalDepth--;
        }
    }

    // A decimal literal, or a function that has one among its arguments, at any depth (coalesce over a column and a literal).
    private static bool CarriesDecimal(Node node) =>
        node is DecimalLit || (node is Call call && AnyCarriesDecimal(call.Arguments));

    private static bool AnyCarriesDecimal(NodeList nodes)
    {
        foreach (var node in nodes)
            if (CarriesDecimal(node)) return true;
        return false;
    }

    // The text of a value: a decimal literal already is one, and the text of a number, a decimal column or a JSON read is the
    // exact text the collation parses.
    private void WriteAsText(Node node)
    {
        if (node is DecimalLit)
        {
            Write(node);
            return;
        }
        W.KwCall(Kw.Cast);
        Write(node);
        W.Kw(Kw.As).Atom("text").Close();
    }
}
