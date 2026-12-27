using System.Text;

namespace Neemle.OrmLite.Sql;

public sealed class SqlWriter
{
    private static readonly string[] Words = BuildWords();

    private readonly StringBuilder _text = new();
    private bool _spaceNext;

    private readonly (string Provider, int Bytes)? _limit;

    public SqlWriter()
    {
    }

    internal SqlWriter((string Provider, int Bytes)? limit) => _limit = limit;

    public SqlWriter Kw(Kw keyword) => Emit(Words[(int)keyword], true, true);

    public SqlWriter KwCall(Kw keyword) => Emit(Words[(int)keyword], true, false).Emit('(', false, false);

    public SqlWriter Atom(string atom) => Emit(atom, true, true);

    public SqlWriter Func(string atom) => Emit(atom, true, false).Emit('(', false, false);

    public SqlWriter Attach(string token) => Emit(token, false, false);

    // A prefix operator: a space before it and none after, so it stands against the operand that follows (+CAST(...)).
    internal SqlWriter Prefix(string token) => Emit(token, true, false);

    public SqlWriter Ident(string name)
    {
        var quoted = Quoted(name);
        Hold(name);
        return Emit(quoted, true, true);
    }

    internal SqlWriter BareName(string name)
    {
        HoldParts(name);
        return Emit(name, true, true);
    }

    internal SqlWriter FuncName(string name)
    {
        HoldParts(name);
        return Func(name);
    }

    public SqlWriter Bare(string name) => Emit(name, true, true);

    public SqlWriter Param(string prefix, string name) => Emit(prefix + name, true, true);

    public SqlWriter Int(long value) => Emit(value.ToString(System.Globalization.CultureInfo.InvariantCulture), true, true);

    public SqlWriter Str(string value) =>
        Emit("'" + Whole(value, "string literal", "value").Replace("'", "''") + "'", true, true);

    public SqlWriter Open() => Emit('(', true, false);

    public SqlWriter CallOpen() => Emit('(', false, false);

    public SqlWriter Close() => Emit(')', false, true);

    public SqlWriter OpenBracket() => Emit('[', false, false);

    public SqlWriter CloseBracket() => Emit(']', false, true);

    public SqlWriter Semicolon() => Emit(';', false, true);

    public SqlWriter Blank() => Emit(" ", false, false);

    public SqlWriter Comma() => Emit(',', false, true);

    public SqlWriter Dot() => Emit('.', false, false);

    public override string ToString() => _text.ToString();

    private SqlWriter Emit(char token, bool spaceBefore, bool spaceAfter) =>
        Emit(token.ToString(), spaceBefore, spaceAfter);

    private SqlWriter Emit(string token, bool spaceBefore, bool spaceAfter)
    {
        if (_spaceNext && spaceBefore) _text.Append(' ');
        _text.Append(token);
        _spaceNext = spaceAfter;
        return this;
    }

    private void HoldParts(string name)
    {
        if (_limit is not { } limit || name is null || name.Length <= limit.Bytes / 3) return;
        if (name.AsSpan().IndexOfAny('.', '"') < 0) Hold(name);
        else foreach (var part in NameParts(name)) Hold(part);
    }

    internal static IReadOnlyList<string> NameParts(string name)
    {
        var parts = new List<string>();
        var part = new StringBuilder(name.Length);
        var quoted = false;
        for (var i = 0; i < name.Length; i++)
        {
            var current = name[i];
            if (quoted && current == '"' && i + 1 < name.Length && name[i + 1] == '"') part.Append(name[i++]);
            else if (current == '"') quoted = !quoted;
            else if (current == '.' && !quoted)
            {
                parts.Add(part.ToString());
                part.Clear();
            }
            else part.Append(current);
        }
        parts.Add(part.ToString());
        return parts;
    }

    private void Hold(string name)
    {
        if (_limit is not { } limit || name.Length <= limit.Bytes / 3) return;
        var bytes = Encoding.UTF8.GetByteCount(name);
        if (bytes > limit.Bytes)
            throw new IdentifierTooLongException(
                limit.Provider, "identifier", Whole(name, "name", "identifier"), bytes, limit.Bytes);
    }

    private static string Quoted(string identifier) =>
        '"' + Whole(identifier, "name", "identifier").Replace("\"", "\"\"") + '"';

    // A NUL or half of a surrogate pair reaches the engine as other text (U+FFFD, a cut-off string) and names another
    // object or holds another value: refuse it, never rewrite it (ORML-367). Every name and string literal passes here,
    // the Fragment route of the maintenance statements included, which never meets a node compile. A name is shown
    // around the defect; a string literal is a value, possibly a secret, and is never repeated (NameRules.Text says
    // the same), so it gets the code point and the index only.
    private static string Whole(string text, string what, string parameter)
    {
        var at = TextDefects.FirstDefectAt(text);
        if (at < 0) return text;
        var defect = TextDefects.Of(text[at].ToString())!
            .Replace("SQL text literal", "SQL " + what, StringComparison.Ordinal);
        var near = what == "name" ? $", near \"{TextDefects.Shown(Window(text, at))}\"" : "";
        throw new ArgumentException(
            $"a SQL {what} holds {defect} (U+{(int)text[at]:X4} at index {at}{near}); it is refused, not rewritten.",
            parameter);
    }

    // 30 units each side of the defect; a whole surrogate pair on an edge is shown whole, never as an orphan half.
    private static string Window(string text, int at)
    {
        var from = Math.Max(0, at - 30);
        var to = Math.Min(text.Length, at + 31);
        if (from > 0 && char.IsLowSurrogate(text[from]) && char.IsHighSurrogate(text[from - 1])) from--;
        if (to < text.Length && char.IsHighSurrogate(text[to - 1]) && char.IsLowSurrogate(text[to])) to++;
        return text[from..to];
    }

    private static string[] BuildWords()
    {
        var names = Enum.GetNames<Kw>();
        var words = new string[names.Length];
        for (var i = 0; i < names.Length; i++) words[i] = Spell(names[i]);
        return words;
    }

    private static string Spell(string name)
    {
        var sb = new StringBuilder(name.Length + 2);
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && char.IsLower(name[i - 1])) sb.Append('_');
            sb.Append(char.ToUpperInvariant(name[i]));
        }
        return sb.ToString();
    }
}
