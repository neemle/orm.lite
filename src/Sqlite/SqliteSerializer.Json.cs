using System.Globalization;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteSerializer
{
    public override void Visit(Cast node)
    {
        if (node.Type == CastType.Json)
        {
            Call(SqliteJsonFunctions.Normalize, node.Operand);
            return;
        }
        if (node.Type == CastType.Text && node.Operand is Param { Value: bool or decimal } parameter)
        {
            base.Visit(node with { Operand = parameter with { Value = TextOf(parameter.Value) } });
            return;
        }
        base.Visit(node);
    }

    public override void Visit(Comparable node)
    {
        if (_decimalDepth > 0 && node.Order == JsonValueOrder.Number)
        {
            Call(SqliteJsonFunctions.NumberText, node.Operand);
            return;
        }
        switch (node.Order)
        {
            case JsonValueOrder.Text:
                Write(node.Operand);
                break;
            case JsonValueOrder.Number:
                Call(SqliteJsonFunctions.Number, node.Operand);
                break;
            case JsonValueOrder.Boolean:
                Call(SqliteJsonFunctions.Boolean, node.Operand);
                break;
            default:
                throw new NotSupportedException(
                    $"{nameof(SqliteSerializer)} has no rule for JsonValueOrder.{node.Order}; Text is compared as the extracted text, so an arrival here is a new member of the enum that this serializer was not given an arm for.");
        }
    }

    // The read of Db.MovedFieldEquals compares a JSON member read with the value cast to text. SQLite gives CAST(x AS text) text
    // affinity and a user function's result none, and an index over the function serves a comparison only when the comparand
    // has no affinity either, so CAST(@p AS text) alone scans. A unary plus is SQLite's no-op that drops the affinity: the
    // value and the type are the same, and the plan is a search over the index. Any other comparison is the base text.
    // The rule lives here, called from the one Visit(Compare) override of this serializer (the decimal rule in
    // SqliteSerializer.Literals.cs), and repeats the three lines of the base comparison below: keep them in step with
    // StandardSerializer.Visit(Compare) (ORML-412, a deviation from the ADR, which counted no override here).
    private void WriteComparison(Compare node)
    {
        var plusOnLeft = IsTextCast(node.Left) && node.Right is JsonKeyText;
        var plusOnRight = node.Left is JsonKeyText && IsTextCast(node.Right);
        if (!plusOnLeft && !plusOnRight)
        {
            base.Visit(node);
            return;
        }
        if (plusOnLeft) W.Prefix("+");
        Write(node.Left);
        W.Atom(OperatorOf(node.Op));
        if (plusOnRight) W.Prefix("+");
        Write(node.Right);
    }

    private static bool IsTextCast(Node node) => node is Cast { Type: CastType.Text };

    public override void Visit(JsonKeyText node) => Call(SqliteJsonFunctions.KeyText, node.Document, node.Key);

    public override void Visit(JsonKeyExists node) => Call(SqliteJsonFunctions.HasKey, node.Document, node.Key);

    public override void Visit(JsonArrayContainsString node) =>
        Call(SqliteJsonFunctions.ArrayHas, node.Document, node.Key, node.Value);

    public override void Visit(JsonArrayContainsAny node)
    {
        W.Open();
        var first = true;
        foreach (var value in node.Values)
        {
            if (!first) W.Kw(Kw.Or);
            first = false;
            Call(SqliteJsonFunctions.ArrayHas, node.Document, node.Key, value);
        }
        W.Close();
    }

    public override void Visit(OptionRank node)
    {
        if (node.Options.Count == 0)
            throw new ArgumentException(
                "an arrangement with no options ranks every row NULL, which orders nothing; "
                + "Query<T> compares the extracted value instead of building this node.",
                nameof(node));
        W.Kw(Kw.Case);
        Write(node.Needle);
        var rank = 0;
        foreach (var option in node.Options)
        {
            W.Kw(Kw.When);
            Write(option);
            W.Kw(Kw.Then).Int(++rank);
        }
        W.Kw(Kw.End);
    }

    public override void Visit(MovedNumberOrEpochMillis node)
    {
        W.KwCall(Kw.Coalesce);
        Call(SqliteJsonFunctions.Double, new JsonKeyText(node.Document, node.Key));
        W.Comma();
        Call(SqliteJsonFunctions.EpochMillis, node.Timestamp);
        W.Close();
    }

    // A custom field read by the kind it must be (ORML-311): one deterministic connection function, so it is legal in
    // an index expression; the field is a quoted literal, so the text equals the custom-field index expression.
    public override void Visit(CustomFieldRead node)
    {
        W.Func(SqliteJsonFunctions.Field);
        Write(node.Document);
        W.Comma().Str(node.Field).Comma().Str(KindText(node.Kind)).Close();
    }

    public override void Visit(CustomFieldOperand node)
    {
        switch (node.Kind)
        {
            case CustomFieldKind.Text:
                Write(node.Text);
                break;
            case CustomFieldKind.Number:
                Call(SqliteJsonFunctions.Number, node.Text);
                break;
            case CustomFieldKind.Boolean:
                Call(SqliteJsonFunctions.Boolean, node.Text);
                break;
            case CustomFieldKind.Instant:
                Call(SqliteJsonFunctions.Instant, node.Text);
                break;
            default:
                throw new NotSupportedException(
                    $"{nameof(SqliteSerializer)} has no operand for CustomFieldKind.{node.Kind}; only Text, Number, Boolean and Instant are compared with a value.");
        }
    }

    private static string KindText(CustomFieldKind kind) => kind switch
    {
        CustomFieldKind.Text => SqliteJsonFunctions.KindText,
        CustomFieldKind.Number => SqliteJsonFunctions.KindNumber,
        CustomFieldKind.Boolean => SqliteJsonFunctions.KindBoolean,
        CustomFieldKind.Instant => SqliteJsonFunctions.KindInstant,
        CustomFieldKind.Present => SqliteJsonFunctions.KindPresent,
        _ => throw new NotSupportedException(
            $"{nameof(SqliteSerializer)} has no rule for CustomFieldKind.{kind}; an arrival here is a new member of the enum that this serializer was not given an arm for."),
    };

    public override void Visit(JsonDocumentOrEmpty node)
    {
        W.KwCall(Kw.Coalesce);
        Write(node.Document);
        W.Comma().Str(SqliteJsonDataLiterals.EmptyDocument).Close();
    }

    public override void Visit(JsonConcat node) => Call(SqliteJsonFunctions.Concat, node.Left, node.Right);

    public override void Visit(JsonRemoveKey node) => Call(SqliteJsonFunctions.Remove, node.Document, node.Key);

    public override void Visit(JsonObjectOf node) => Call(SqliteJsonFunctions.ObjectOf, node.Key, node.Value);

    public override void Visit(JsonIntOrZero node) => Call(SqliteJsonFunctions.IntOrZero, node.Text);

    private void Call(string function, params Node[] arguments)
    {
        W.Func(function);
        WriteSeparated(arguments);
        W.Close();
    }

    private static string TextOf(object? value) => value switch
    {
        bool flag => flag ? "true" : "false",
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        _ => throw new NotSupportedException($"{nameof(SqliteSerializer)} has no text spelling for a {value?.GetType().Name} parameter."),
    };
}
