using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteSerializer
{
    // How many nodes that carry a decimal literal are being written around the node at hand. Below such a node every JSON
    // member read in Number order is written as the exact text of the number, not as a double (see Visit(Comparable)), at any
    // depth: a function of a function of a read is exact too.
    private int _decimalDepth;

    // ORML-285: SQLite has no uuid function, so a new uuid is a version-4 text built from core functions only (no registered
    // function, no connection hook): lower(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2)
    // || '-' || substr('89ab', 1 + (random() & 3), 1) || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6))). Each
    // randomblob and random() is evaluated for every row; `random() & 3` and not abs(random()) % 4, because abs of the
    // smallest integer raises.
    public override void Visit(NewUuid node)
    {
        W.Func("lower");
        RandomHex(4, false);
        W.Atom("||").Str("-").Atom("||");
        RandomHex(2, false);
        W.Atom("||").Str("-4").Atom("||");
        RandomHex(2, true);
        W.Atom("||").Str("-").Atom("||");
        W.Func("substr").Str("89ab").Comma().Int(1).Atom("+").Open().Func("random").Close().Atom("&").Int(3).Close().Comma().Int(1).Close();
        W.Atom("||");
        RandomHex(2, true);
        W.Atom("||").Str("-").Atom("||");
        RandomHex(6, false);
        W.Close();
    }

    // hex(randomblob(bytes)), or its text without the first character.
    private void RandomHex(int bytes, bool withoutFirst)
    {
        if (withoutFirst) W.Func("substr");
        W.Func("hex").Func("randomblob").Int(bytes).Close().Close();
        if (withoutFirst) W.Comma().Int(2).Close();
    }

    protected override bool ConflictNeedsFilter => true;

    // ORML-353 (D2): a flag is written as 1 or 0 wherever an expression can see columns (an index filter, a
    // WHERE, a CHECK, an ON, a projection, a SET). SQLite reads the bare words true and false as a column or
    // other object of that name when one exists, so `active = true` compares two columns on a table that has a
    // column called true. A column DEFAULT cannot see columns, so it keeps the words, which are also the text the
    // catalogue and orphan readers expect there (SqliteSchemaTypes.Default, SqliteOrphanDefaults.Constant).
    private int _defaultDepth;

    // The orphan guard compares a stored definition with the text this library writes, and an index written by an
    // earlier version carries the words true and false: it asks for that spelling too.
    internal bool LegacyFlags { get; init; }

    public override void Visit(BoolLit node)
    {
        if (_defaultDepth > 0 || LegacyFlags) base.Visit(node);
        else W.Int(node.Value ? 1 : 0);
    }

    private void WriteDefault(Node value)
    {
        _defaultDepth++;
        try
        {
            Write(value);
        }
        finally
        {
            _defaultDepth--;
        }
    }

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
            WriteComparison(node);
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
