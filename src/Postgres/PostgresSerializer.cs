using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresSerializer : StandardSerializer, ISchemaDiffDdlSerializer
{
    internal override (string Provider, int Bytes)? IdentifierLimit =>
        (PostgresProvider.Instance.Id, PostgresProvider.MaxIdentifierBytes);

    public override void Visit(ClockNow node) => W.Func("now").Close();

    public override void Visit(NewUuid node) => W.Func("gen_random_uuid").Close();

    public override void Visit(RowLock node)
    {
        if (node.Strength == RowLockStrength.KeyPreserving)
        {
            W.Kw(Kw.For).Kw(Kw.No).Kw(Kw.Key).Kw(Kw.Update);
            return;
        }
        base.Visit(node);
    }

    public override void Visit(Cast node)
    {
        if (node.Type == CastType.Text)
        {
            base.Visit(node);
            return;
        }
        Write(node.Operand);
        W.Attach("::");
        WriteCastType(node.Type);
    }

    protected override void WriteCastType(CastType type)
    {
        if (type == CastType.Json) W.Atom("jsonb");
        else base.WriteCastType(type);
    }

    public override void Visit(ILike node)
    {
        Write(node.Operand);
        W.Atom("ILIKE");
        Write(node.Pattern);
        WriteEscapeClause(node.Escape);
    }

    public override void Visit(Aggregate node)
    {
        var trimmed = node.Function switch
        {
            AggregateFn.DecimalAvg => node.Scale > 2,
            AggregateFn.DecimalSumOrZero => node.Scale > 4,
            _ => false,
        };
        if (!trimmed)
        {
            base.Visit(node);
            return;
        }
        W.Func("trim_scale");
        base.Visit(node);
        W.Close();
    }

    public override void Visit(AnyOf node)
    {
        Write(node.Operand);
        W.Atom("=").KwCall(Kw.Any);
        Write(node.Values);
        W.Close();
    }

    public override void Visit(Comparable node)
    {
        if (node.Order == JsonValueOrder.Text)
        {
            Write(node.Operand);
            return;
        }
        var type = TypeOf(node.Order);
        W.Open().Kw(Kw.Case).Kw(Kw.When).Func("pg_input_is_valid");
        Write(node.Operand);
        W.Comma().Str(type).Close().Kw(Kw.Then);
        Write(node.Operand);
        W.Kw(Kw.End).Close().Attach("::").Atom(type);
    }

    public override void Visit(JsonKeyText node)
    {
        W.Open();
        Write(node.Document);
        W.Atom("->>");
        Write(node.Key);
        W.Close();
    }

    public override void Visit(JsonKeyExists node)
    {
        W.Func("jsonb_exists");
        Write(node.Document);
        W.Comma();
        Write(node.Key);
        W.Close();
    }

    public override void Visit(JsonArrayContainsString node)
    {
        W.Open().Func("jsonb_typeof");
        WriteExtracted(node.Document, node.Key);
        W.Close().Atom("=").Str("array").Kw(Kw.And).Func("jsonb_exists");
        WriteExtracted(node.Document, node.Key);
        W.Comma();
        Write(node.Value);
        W.Close().Close();
    }

    public override void Visit(JsonArrayContainsAny node)
    {
        W.Open().Func("jsonb_typeof");
        WriteExtracted(node.Document, node.Key);
        W.Close().Atom("=").Str("array").Kw(Kw.And).Open();
        var first = true;
        foreach (var value in node.Values)
        {
            if (!first) W.Kw(Kw.Or);
            first = false;
            WriteExtracted(node.Document, node.Key);
            W.Atom("@>").Func("to_jsonb");
            Write(new Cast(value, CastType.Text));
            W.Close();
        }
        W.Close().Close();
    }

    public override void Visit(OptionRank node)
    {
        if (node.Options.Count == 0)
            throw new ArgumentException(
                "an arrangement with no options ranks every row NULL, which orders nothing; "
                + "Query<T> compares the extracted value instead of building this node.",
                nameof(node));
        W.Func("array_position").Kw(Kw.Array).OpenBracket();
        WriteSeparated(node.Options);
        W.CloseBracket().Attach("::").Atom("text").OpenBracket().CloseBracket().Comma();
        Write(node.Needle);
        W.Close();
    }

    public override void Visit(MovedNumberOrEpochMillis node)
    {
        var text = new JsonKeyText(node.Document, node.Key);
        W.KwCall(Kw.Coalesce).Open().Kw(Kw.Case).Kw(Kw.When).Func("pg_input_is_valid");
        Write(text);
        W.Comma().Str(PostgresDataLiterals.DoublePrecision).Close().Kw(Kw.Then);
        Write(text);
        W.Kw(Kw.End).Close().Attach("::").Atom("double").Atom("precision").Comma();
        W.KwCall(Kw.Floor).KwCall(Kw.Extract).Atom("EPOCH").Kw(Kw.From);
        Write(node.Timestamp);
        W.Close().Atom("*").Int(1000).Close().Attach("::").Atom("double").Atom("precision").Close();
    }

    // A custom field read by the kind it must be (ORML-311): another stored kind, an absent key and JSON null are NULL.
    // The field is a quoted literal, so the text equals the custom-field index expression. Text, Number, Boolean and
    // Present use immutable functions only (jsonb_typeof, ->, ->>, the jsonb casts), so they are valid in an index
    // expression; Instant uses a stable cast and is query-only here.
    public override void Visit(CustomFieldRead node)
    {
        W.Open();
        switch (node.Kind)
        {
            case CustomFieldKind.Text:
                WriteWhenKind(node, "string");
                WriteFieldText(node);
                W.Kw(Kw.End).Ddl(DdlKw.Collate).Ident("C");
                break;
            case CustomFieldKind.Number:
                WriteWhenKind(node, "number");
                WriteField(node);
                W.Attach("::").Atom("numeric");
                W.Kw(Kw.End);
                break;
            case CustomFieldKind.Boolean:
                WriteWhenKind(node, "boolean");
                WriteField(node);
                W.Attach("::").Atom("boolean");
                W.Kw(Kw.End);
                break;
            case CustomFieldKind.Present:
                W.Kw(Kw.Case).Kw(Kw.When).Func("jsonb_typeof");
                WriteField(node);
                W.Close().Atom("<>").Str("null").Kw(Kw.Then).Atom("true").Kw(Kw.End);
                break;
            case CustomFieldKind.Instant:
                WriteInstant(node);
                break;
            default:
                throw new NotSupportedException(
                    $"{nameof(PostgresSerializer)} has no rule for CustomFieldKind.{node.Kind}; an arrival here is a new member of the enum that this serializer was not given an arm for.");
        }
        W.Close();
    }

    public override void Visit(CustomFieldOperand node)
    {
        switch (node.Kind)
        {
            case CustomFieldKind.Text:
                Write(node.Text);
                return;
            case CustomFieldKind.Number:
                Write(node.Text);
                W.Attach("::").Atom("numeric");
                return;
            case CustomFieldKind.Boolean:
                Write(node.Text);
                W.Attach("::").Atom("boolean");
                return;
            case CustomFieldKind.Instant:
                Write(node.Text);
                W.Attach("::").Atom("timestamptz");
                return;
            default:
                throw new NotSupportedException(
                    $"{nameof(PostgresSerializer)} has no operand for CustomFieldKind.{node.Kind}; only Text, Number, Boolean and Instant are compared with a value.");
        }
    }

    // CASE WHEN jsonb_typeof(D -> 'f') = '<kind>' THEN
    private void WriteWhenKind(CustomFieldRead node, string kind)
    {
        W.Kw(Kw.Case).Kw(Kw.When).Func("jsonb_typeof");
        WriteField(node);
        W.Close().Atom("=").Str(kind).Kw(Kw.Then);
    }

    // (D -> 'f')
    private void WriteField(CustomFieldRead node) => WriteExtracted(node.Document, new StringLit(node.Field));

    // (D ->> 'f')
    private void WriteFieldText(CustomFieldRead node)
    {
        W.Open();
        Write(node.Document);
        W.Atom("->>").Atom(TextLiteral(node.Field));
        W.Close();
    }

    // Nested CASEs, not AND, which has no evaluation order: the cast must not run on a text that is not an instant.
    private void WriteInstant(CustomFieldRead node)
    {
        WriteWhenKind(node, "string");
        W.Kw(Kw.Case).Kw(Kw.When);
        WriteFieldText(node);
        W.Atom("~").Str(CustomFieldKinds.InstantPattern).Kw(Kw.Then);
        W.Kw(Kw.Case).Kw(Kw.When).Func("pg_input_is_valid");
        WriteFieldText(node);
        W.Comma().Str("timestamptz").Close().Kw(Kw.Then);
        WriteFieldText(node);
        W.Attach("::").Atom("timestamptz").Kw(Kw.End).Kw(Kw.End).Kw(Kw.End);
    }

    public override void Visit(ClockPlusMinutes node)
    {
        Write(new ClockNow());
        W.Atom("+").Func("make_interval").Atom("mins").Atom("=>");
        Write(node.Minutes);
        W.Close();
    }

    public override void Visit(NamedLock node)
    {
        W.Func(node.Kind == NamedLockKind.Shared ? "pg_advisory_xact_lock_shared" : "pg_advisory_xact_lock")
            .Func("hashtextextended");
        Write(node.Key);
        W.Comma().Int(0).Close().Close();
    }

    public override void Visit(JsonDocumentOrEmpty node)
    {
        W.KwCall(Kw.Coalesce);
        Write(node.Document);
        W.Comma().Str("{}").Attach("::").Atom("jsonb").Close();
    }

    public override void Visit(JsonConcat node)
    {
        Write(node.Left);
        W.Atom("||");
        Write(node.Right);
    }

    public override void Visit(JsonRemoveKey node)
    {
        W.Open();
        Write(node.Document);
        W.Atom("-");
        Write(node.Key);
        W.Attach("::").Atom("text");
        W.Close();
    }

    public override void Visit(JsonObjectOf node)
    {
        W.Func("jsonb_build_object");
        Write(node.Key);
        W.Attach("::").Atom("text");
        W.Comma();
        Write(node.Value);
        W.Close();
    }

    public override void Visit(JsonIntOrZero node)
    {
        W.KwCall(Kw.Coalesce).KwCall(Kw.Nullif);
        Write(node.Text);
        W.Comma().Str("").Close().Attach("::").Atom("int").Comma().Int(0).Close();
    }

    private void WriteExtracted(Node document, Node key)
    {
        W.Open();
        Write(document);
        W.Atom("->");
        Write(key);
        W.Close();
    }

    private string TypeOf(JsonValueOrder order) => order switch
    {
        JsonValueOrder.Number => "numeric",
        JsonValueOrder.Boolean => "boolean",
        _ => throw new NotSupportedException(
            $"{nameof(PostgresSerializer)} renders no SQL type for JsonValueOrder.{order}; Text is compared as the "
            + "extracted text and never reaches this switch, so an arrival here is a new member of "
            + "the enum that this serializer was not given an arm for."),
    };
}
