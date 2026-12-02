using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteSerializer
{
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
        WriteAsText(node.Left);
        W.Atom(SqliteDecimal.CollateKeyword).Atom(SqliteDecimal.Collation);
        W.Atom(OperatorOf(node.Op));
        WriteAsText(node.Right);
    }

    public override void Visit(InList node)
    {
        if (!CarriesDecimal(node.Operand) && !AnyCarriesDecimal(node.Items))
        {
            base.Visit(node);
            return;
        }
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

    // A decimal literal, or a function that has one among its arguments (coalesce over a column and a literal).
    private static bool CarriesDecimal(Node node) =>
        node is DecimalLit || (node is Call call && AnyCarriesDecimal(call.Arguments));

    private static bool AnyCarriesDecimal(NodeList nodes)
    {
        foreach (var node in nodes)
            if (CarriesDecimal(node)) return true;
        return false;
    }

    // A JSON number read for a decimal comparison is not taken through a double (the read for ordering is one, and a double
    // keeps 53 bits): it is the text of the member itself when the member reads as a number and null when it does not, as
    // PostgreSQL reads it, and the decimal collation compares that text exactly.
    private void WriteExactJsonNumber(Node member)
    {
        W.KwCall(Kw.Cast).Open().Kw(Kw.Case).Kw(Kw.When);
        Call(SqliteJsonFunctions.Number, member);
        W.Kw(Kw.Is).Kw(Kw.Not).Kw(Kw.Null).Kw(Kw.Then);
        Write(member);
        W.Kw(Kw.End).Close().Kw(Kw.As).Atom("text").Close();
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
        if (node is Comparable { Order: JsonValueOrder.Number } number)
        {
            WriteExactJsonNumber(number.Operand);
            return;
        }
        W.KwCall(Kw.Cast);
        Write(node);
        W.Kw(Kw.As).Atom("text").Close();
    }
}
