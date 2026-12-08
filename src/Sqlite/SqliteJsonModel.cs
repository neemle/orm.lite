using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Neemle.OrmLite.Sqlite;

internal abstract record JsonValueNode;

internal sealed record JsonObjectNode(IReadOnlyList<KeyValuePair<string, JsonValueNode>> Members) : JsonValueNode
{
    internal JsonValueNode? Find(string key)
    {
        foreach (var member in Members)
            if (string.Equals(member.Key, key, StringComparison.Ordinal)) return member.Value;
        return null;
    }
}

internal sealed record JsonArrayNode(IReadOnlyList<JsonValueNode> Items) : JsonValueNode;

internal sealed record JsonStringNode(string Text) : JsonValueNode;

internal sealed record JsonNumberNode(string Text) : JsonValueNode;

internal sealed record JsonBoolNode(bool Value) : JsonValueNode;

// A member of a document that nests deeper than the whole-document reads build (ORML-523): it is known to be there and to be valid,
// and is never built, so a read that has to write it or look into it refuses it.
internal sealed record JsonDeepNode : JsonValueNode
{
    internal static readonly JsonDeepNode Instance = new();
}

internal sealed record JsonNullNode : JsonValueNode
{
    internal static readonly JsonNullNode Instance = new();
}

internal static class SqliteJsonModel
{
    private const int MaxDepth = 1000;

    // The depth the document reader accepts for a read of one key. The walk keeps no stack of calls, but the parse of System.Text.Json
    // costs more than linear in the depth (about 100 ms at 5000 levels, seconds at 80000), so the depth is held here and a
    // document deeper than this is refused as a whole.
    private const int MaxDocumentDepth = 5000;

    private const int MaxWholeDigits = 131072;

    private const int MaxScale = 16383;

    // What Parse reads, except that a member of the top level that nests deeper than MaxDepth allows is a JsonDeepNode instead of
    // a refusal of the whole document: a read of a shallow key beside it succeeds, and a read of that member refuses. A document
    // that Parse accepts reads as Parse reads it, and a document that is no JSON or holds a text or number Parse refuses is
    // refused wherever the fault is. Used by the reads of one key at the top of a document.
    internal static JsonValueNode ParseShallow(string text)
    {
        try
        {
            return Parse(text);
        }
        catch (FormatException error) when (error.InnerException is JsonException)
        {
            // Deeper than MaxDepth, or no JSON at all: the read below tells which.
        }
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxDocumentDepth });
        }
        catch (JsonException error)
        {
            throw new FormatException("invalid input syntax for type json: " + error.Message, error);
        }
        using (document)
        {
            try
            {
                return TopLevel(document.RootElement);
            }
            catch (InvalidOperationException error)
            {
                throw new FormatException("invalid input syntax for type json: " + error.Message, error);
            }
        }
    }

    internal static FormatException TooDeep() =>
        new FormatException("invalid input syntax for type json: the value nests deeper than " + MaxDepth + " levels.");

    private static JsonValueNode TopLevel(JsonElement root)
    {
        switch (root.ValueKind)
        {
            case JsonValueKind.Object:
                var unique = new Dictionary<string, JsonValueNode>(StringComparer.Ordinal);
                foreach (var property in root.EnumerateObject()) unique[Checked(property.Name)] = Member(property.Value);
                return Sorted(unique);
            case JsonValueKind.Array:
                return new JsonArrayNode(root.EnumerateArray().Select(Member).ToList());
            default:
                return Convert(root);
        }
    }

    // The member as Parse builds it where it nests no deeper than the top level leaves room for, else not built; either way its
    // texts and numbers are checked as Parse checks them.
    private static JsonValueNode Member(JsonElement element) => Walk(element) < MaxDepth ? Convert(element) : JsonDeepNode.Instance;

    // The depth of the element (a scalar is 0, an empty array 1), checking every name, string and number on the way, with a
    // stack of its own instead of calls.
    private static int Walk(JsonElement start)
    {
        var deepest = 0;
        var pending = new Stack<(JsonElement Element, int Level)>();
        pending.Push((start, 0));
        while (pending.Count > 0)
        {
            var (element, level) = pending.Pop();
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    deepest = Math.Max(deepest, level + 1);
                    foreach (var property in element.EnumerateObject())
                    {
                        Checked(property.Name);
                        pending.Push((property.Value, level + 1));
                    }
                    break;
                case JsonValueKind.Array:
                    deepest = Math.Max(deepest, level + 1);
                    foreach (var item in element.EnumerateArray()) pending.Push((item, level + 1));
                    break;
                case JsonValueKind.String:
                    Checked(element.GetString());
                    break;
                case JsonValueKind.Number:
                    CanonicalNumber(element.GetRawText());
                    break;
            }
        }
        return deepest;
    }

    internal static JsonValueNode Parse(string text)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxDepth });
        }
        catch (JsonException error)
        {
            throw new FormatException("invalid input syntax for type json: " + error.Message, error);
        }
        using (document)
        {
            try
            {
                return Convert(document.RootElement);
            }
            catch (InvalidOperationException error)
            {
                throw new FormatException("invalid input syntax for type json: " + error.Message, error);
            }
        }
    }

    private static JsonValueNode Convert(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => ObjectOf(element),
        JsonValueKind.Array => new JsonArrayNode(element.EnumerateArray().Select(Convert).ToList()),
        JsonValueKind.String => new JsonStringNode(Checked(element.GetString())),
        JsonValueKind.Number => new JsonNumberNode(CanonicalNumber(element.GetRawText())),
        JsonValueKind.True => new JsonBoolNode(true),
        JsonValueKind.False => new JsonBoolNode(false),
        _ => JsonNullNode.Instance,
    };

    private static string Checked(string? text)
    {
        if (text is null || text.Contains('\0'))
            throw new FormatException("unsupported Unicode escape sequence: \\u0000 cannot be converted to text.");
        return text;
    }

    private static JsonObjectNode ObjectOf(JsonElement element)
    {
        var unique = new Dictionary<string, JsonValueNode>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject()) unique[Checked(property.Name)] = Convert(property.Value);
        return Sorted(unique);
    }

    internal static JsonObjectNode Sorted(Dictionary<string, JsonValueNode> members)
    {
        var list = members.ToList();
        list.Sort((a, b) => CompareKeys(a.Key, b.Key));
        return new JsonObjectNode(list);
    }

    private static int CompareKeys(string left, string right)
    {
        var x = Encoding.UTF8.GetBytes(left);
        var y = Encoding.UTF8.GetBytes(right);
        return x.Length != y.Length ? x.Length.CompareTo(y.Length) : x.AsSpan().SequenceCompareTo(y);
    }

    internal static string Write(JsonValueNode node)
    {
        var text = new StringBuilder();
        Write(node, text);
        return text.ToString();
    }

    internal static string? Text(JsonValueNode node) => node switch
    {
        JsonNullNode => null,
        JsonStringNode s => s.Text,
        _ => Write(node),
    };

    private static void Write(JsonValueNode node, StringBuilder text)
    {
        switch (node)
        {
            case JsonObjectNode o:
                text.Append('{');
                for (var i = 0; i < o.Members.Count; i++)
                {
                    if (i > 0) text.Append(',').Append(' ');
                    WriteString(o.Members[i].Key, text);
                    text.Append(':').Append(' ');
                    Write(o.Members[i].Value, text);
                }
                text.Append('}');
                break;
            case JsonArrayNode a:
                text.Append('[');
                for (var i = 0; i < a.Items.Count; i++)
                {
                    if (i > 0) text.Append(',').Append(' ');
                    Write(a.Items[i], text);
                }
                text.Append(']');
                break;
            case JsonStringNode s:
                WriteString(s.Text, text);
                break;
            case JsonNumberNode n:
                text.Append(n.Text);
                break;
            case JsonBoolNode b:
                text.Append(b.Value ? "true" : "false");
                break;
            case JsonDeepNode:
                throw TooDeep();
            default:
                text.Append("null");
                break;
        }
    }

    private static void WriteString(string value, StringBuilder text)
    {
        text.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"':
                    text.Append('\\').Append('"');
                    break;
                case '\\':
                    text.Append('\\').Append('\\');
                    break;
                case '\b':
                    text.Append('\\').Append('b');
                    break;
                case '\f':
                    text.Append('\\').Append('f');
                    break;
                case '\n':
                    text.Append('\\').Append('n');
                    break;
                case '\r':
                    text.Append('\\').Append('r');
                    break;
                case '\t':
                    text.Append('\\').Append('t');
                    break;
                default:
                    if (c < ' ') text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else text.Append(c);
                    break;
            }
        }
        text.Append('"');
    }

    internal static string CanonicalNumber(string raw)
    {
        var i = 0;
        var negative = raw[0] == '-';
        if (negative) i++;
        var wholeStart = i;
        while (i < raw.Length && char.IsAsciiDigit(raw[i])) i++;
        var whole = raw[wholeStart..i];
        var fraction = "";
        if (i < raw.Length && raw[i] == '.')
        {
            var fractionStart = ++i;
            while (i < raw.Length && char.IsAsciiDigit(raw[i])) i++;
            fraction = raw[fractionStart..i];
        }
        long exponent = 0;
        if (i < raw.Length && (raw[i] == 'e' || raw[i] == 'E'))
        {
            if (!long.TryParse(raw.AsSpan(i + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent))
                throw new FormatException("value overflows numeric format");
        }
        var digits = whole + fraction;
        var point = whole.Length + exponent;
        var scale = Math.Max(0, fraction.Length - exponent);
        if (point > MaxWholeDigits || scale > MaxScale || point < -MaxScale)
            throw new FormatException("value overflows numeric format");
        string integerPart;
        string fractionPart;
        if (point <= 0)
        {
            integerPart = "0";
            fractionPart = new string('0', (int)-point) + digits;
        }
        else if (point >= digits.Length)
        {
            integerPart = digits + new string('0', (int)(point - digits.Length));
            fractionPart = "";
        }
        else
        {
            integerPart = digits[..(int)point];
            fractionPart = digits[(int)point..];
        }
        integerPart = integerPart.TrimStart('0');
        if (integerPart.Length == 0) integerPart = "0";
        if (digits.All(d => d == '0'))
        {
            negative = false;
            fractionPart = new string('0', (int)scale);
        }
        return (negative ? "-" : "") + integerPart + (fractionPart.Length > 0 ? "." + fractionPart : "");
    }
}
