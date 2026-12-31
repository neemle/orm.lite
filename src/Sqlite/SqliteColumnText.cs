using System.Globalization;
using System.Text;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

internal enum ColumnClauseKind
{
    NotNull,
    Null,
    PrimaryKey,
    Unique,
    Check,
    Default,
    Collate,
    References,
    Generated,
}

// One clause of a stored column definition, as written (its CONSTRAINT <name> prefix included), and what it is.
internal sealed record ColumnClause(ColumnClauseKind Kind, string Text, string Detail);

// A stored column definition split into its name, its type and its clauses; every part keeps the text it was written with.
internal sealed class ColumnParts(string name, string type, List<ColumnClause> clauses)
{
    internal string Name { get; } = name;

    internal string Type { get; set; } = type;

    internal List<ColumnClause> Clauses { get; } = clauses;

    internal bool IsGenerated => Clauses.Any(c => c.Kind == ColumnClauseKind.Generated);

    internal string Render()
    {
        var text = new StringBuilder(Name);
        if (Type.Length > 0) text.Append(' ').Append(Type);
        foreach (var clause in Clauses) text.Append(' ').Append(clause.Text);
        return text.ToString();
    }
}

/// <summary>
/// ORML-282: the one place that understands a stored column definition. It splits the text of one column of a stored
/// table definition into name, type and clauses by an allow-list (it refuses a clause it does not know, by name, and
/// never guesses), edits clause by clause for a column change, and writes the type-bound and default clauses through
/// the SQLite serializer, so there is one source for them. Keywords are recognised on word tokens only: a quoted name,
/// a text literal or an identifier called like a keyword never segments a definition.
/// </summary>
internal static class SqliteColumnText
{
    private static readonly string[] Starters =
        ["CONSTRAINT", "PRIMARY", "NOT", "NULL", "UNIQUE", "CHECK", "DEFAULT", "COLLATE", "REFERENCES", "GENERATED", "AS"];

    private static readonly string[] Conflicts = ["ROLLBACK", "ABORT", "FAIL", "IGNORE", "REPLACE"];

    private static readonly Func<ColumnClause, bool> DecimalClause = IsDecimalBound;

    internal static bool Starts(SqlToken token) => Starters.Any(token.IsWord);

    /// <summary>Splits the stored text of one column definition; refuses what the allow-list does not cover.</summary>
    internal static ColumnParts Split(TableDefinition definition, string where)
    {
        var text = definition.Text;
        var origin = definition.Tokens[0].Start;
        var tokens = definition.Tokens;
        string Slice(int from, int to) => text[(tokens[from].Start - origin)..(tokens[to - 1].End - origin)];
        NotSupportedException Refuse(string reason) =>
            new(string.Format(CultureInfo.InvariantCulture, SqliteColumnDataLiterals.Refusal, where, reason));

        var i = 1;
        while (i < tokens.Count && !Starts(tokens[i]))
            i = tokens[i].IsSymbol('(') ? Closing(tokens, i, Refuse) + 1 : i + 1;
        var type = i > 1 ? Slice(1, i) : "";
        var clauses = new List<ColumnClause>();
        while (i < tokens.Count)
        {
            var begin = i;
            if (tokens[i].IsWord("CONSTRAINT"))
            {
                if (i + 2 >= tokens.Count || tokens[i + 1].Kind is not (SqlTokenKind.Word or SqlTokenKind.Identifier) || !Starts(tokens[i + 2]) || tokens[i + 2].IsWord("CONSTRAINT"))
                    throw Refuse(SqliteColumnDataLiterals.ConstraintWithoutClause);
                i += 2;
            }
            var (kind, detail) = Clause(tokens, ref i, Refuse);
            clauses.Add(new ColumnClause(kind, Slice(begin, i), detail));
        }
        return new ColumnParts(Slice(0, 1), type, clauses);
    }

    // One token of a CHECK body, as a word of its Detail: a word and a quoted name are one name, folded as SQLite folds
    // (the ASCII letters), so c, "c" and C are the same; a literal and a symbol keep their exact value under a tag no folded
    // name can carry (they are upper case), so 'a' is not a, and 12.2 is not 12, 2. A space inside a value is escaped, so the
    // words of a Detail are its tokens and a literal never reads as a word of its own.
    private static string BodyToken(SqlToken token)
    {
        var value = token.Value.Replace(SqliteColumnDataLiterals.Backslash, SqliteColumnDataLiterals.EscapedBackslash, StringComparison.Ordinal)
            .Replace(SqliteColumnDataLiterals.Space, SqliteColumnDataLiterals.EscapedSpace, StringComparison.Ordinal);
        return token.Kind switch
        {
            SqlTokenKind.Literal => "L:" + value,
            SqlTokenKind.Symbol => "S:" + value,
            _ => AsciiLower(value),
        };
    }

    private static string AsciiLower(string value) => string.Create(value.Length, value, static (span, text) =>
    {
        for (var i = 0; i < text.Length; i++) span[i] = text[i] is >= 'A' and <= 'Z' ? (char)(text[i] + ('a' - 'A')) : text[i];
    });

    private static int Closing(IReadOnlyList<SqlToken> tokens, int open, Func<string, NotSupportedException> refuse)
    {
        var depth = 0;
        for (var i = open; i < tokens.Count; i++)
        {
            if (tokens[i].IsSymbol('(')) depth++;
            else if (tokens[i].IsSymbol(')') && --depth == 0) return i;
        }
        throw refuse(SqliteColumnDataLiterals.OpenParenthesis);
    }

    private static (ColumnClauseKind Kind, string Detail) Clause(
        IReadOnlyList<SqlToken> tokens, ref int i, Func<string, NotSupportedException> refuse)
    {
        var first = tokens[i];
        if (first.IsWord("NOT") && i + 1 < tokens.Count && tokens[i + 1].IsWord("NULL"))
        {
            i += 2;
            OnConflict(tokens, ref i);
            return (ColumnClauseKind.NotNull, "");
        }
        if (first.IsWord("NULL"))
        {
            i++;
            OnConflict(tokens, ref i);
            return (ColumnClauseKind.Null, "");
        }
        if (first.IsWord("PRIMARY") && i + 1 < tokens.Count && tokens[i + 1].IsWord("KEY"))
        {
            i += 2;
            if (i < tokens.Count && (tokens[i].IsWord("ASC") || tokens[i].IsWord("DESC"))) i++;
            OnConflict(tokens, ref i);
            if (i < tokens.Count && tokens[i].IsWord(SqliteDataLiterals.Autoincrement)) i++;
            return (ColumnClauseKind.PrimaryKey, "");
        }
        if (first.IsWord("UNIQUE"))
        {
            i++;
            OnConflict(tokens, ref i);
            return (ColumnClauseKind.Unique, "");
        }
        if (first.IsWord("CHECK"))
        {
            if (i + 1 >= tokens.Count || !tokens[i + 1].IsSymbol('(')) throw refuse(SqliteColumnDataLiterals.CheckWithoutCondition);
            var close = Closing(tokens, i + 1, refuse);
            var body = string.Join(' ', tokens.Skip(i + 2).Take(close - i - 2).Select(BodyToken));
            i = close + 1;
            return (ColumnClauseKind.Check, body);
        }
        if (first.IsWord("DEFAULT"))
        {
            i++;
            Value(tokens, ref i, refuse);
            return (ColumnClauseKind.Default, "");
        }
        if (first.IsWord("COLLATE"))
        {
            if (i + 1 >= tokens.Count || tokens[i + 1].Kind is not (SqlTokenKind.Word or SqlTokenKind.Identifier)) throw refuse(SqliteColumnDataLiterals.CollateWithoutName);
            var name = tokens[i + 1].Value;
            i += 2;
            return (ColumnClauseKind.Collate, name);
        }
        if (first.IsWord("REFERENCES"))
        {
            References(tokens, ref i, refuse);
            return (ColumnClauseKind.References, "");
        }
        if (first.IsWord("GENERATED") || first.IsWord("AS"))
        {
            if (first.IsWord("GENERATED"))
            {
                if (i + 2 >= tokens.Count || !tokens[i + 1].IsWord("ALWAYS") || !tokens[i + 2].IsWord("AS")) throw refuse(SqliteColumnDataLiterals.GeneratedShape);
                i += 2;
            }
            if (i + 1 >= tokens.Count || !tokens[i + 1].IsSymbol('(')) throw refuse(SqliteColumnDataLiterals.GeneratedWithoutExpression);
            i = Closing(tokens, i + 1, refuse) + 1;
            if (i < tokens.Count && (tokens[i].IsWord("STORED") || tokens[i].IsWord("VIRTUAL"))) i++;
            return (ColumnClauseKind.Generated, "");
        }
        // Only a word (a keyword the allow-list does not know) is named; a literal or a quoted name may be a stored value.
        throw refuse(first.Kind == SqlTokenKind.Word
            ? string.Format(CultureInfo.InvariantCulture, SqliteColumnDataLiterals.NotAClause, first.Value)
            : SqliteColumnDataLiterals.NotAWord);
    }

    private static void OnConflict(IReadOnlyList<SqlToken> tokens, ref int i)
    {
        if (i + 2 < tokens.Count && tokens[i].IsWord("ON") && tokens[i + 1].IsWord("CONFLICT") && Conflicts.Any(tokens[i + 2].IsWord)) i += 3;
    }

    private static void References(IReadOnlyList<SqlToken> tokens, ref int i, Func<string, NotSupportedException> refuse)
    {
        i++;
        if (i >= tokens.Count || tokens[i].Kind is not (SqlTokenKind.Word or SqlTokenKind.Identifier)) throw refuse(SqliteColumnDataLiterals.ReferencesWithoutTable);
        i++;
        if (i < tokens.Count && tokens[i].IsSymbol('(')) i = Closing(tokens, i, refuse) + 1;
        while (i < tokens.Count)
        {
            if (tokens[i].IsWord("ON") && i + 2 < tokens.Count && (tokens[i + 1].IsWord("DELETE") || tokens[i + 1].IsWord("UPDATE")))
            {
                i += 2;
                if (tokens[i].IsWord("SET") && i + 1 < tokens.Count && (tokens[i + 1].IsWord("NULL") || tokens[i + 1].IsWord("DEFAULT"))) i += 2;
                else if (tokens[i].IsWord("NO") && i + 1 < tokens.Count && tokens[i + 1].IsWord("ACTION")) i += 2;
                else if (tokens[i].IsWord("CASCADE") || tokens[i].IsWord("RESTRICT")) i++;
                else throw refuse(SqliteColumnDataLiterals.UnknownAction);
            }
            else if (tokens[i].IsWord("MATCH") && i + 1 < tokens.Count && tokens[i + 1].Kind is SqlTokenKind.Word or SqlTokenKind.Identifier) i += 2;
            else if (tokens[i].IsWord("NOT") && i + 1 < tokens.Count && tokens[i + 1].IsWord("DEFERRABLE")) i += 2;
            else if (tokens[i].IsWord("DEFERRABLE")) i++;
            else if (tokens[i].IsWord("INITIALLY") && i + 1 < tokens.Count && (tokens[i + 1].IsWord("DEFERRED") || tokens[i + 1].IsWord("IMMEDIATE"))) i += 2;
            else break;
        }
    }

    // A DEFAULT value is an optional sign and a number, a parenthesised expression to its matching close, or one literal
    // or word. The tokenizer splits a number at its point and at the sign of an exponent, so a number is re-joined from
    // adjacent tokens by the rules of NumberEnd; a value that is none of these is refused.
    private static void Value(IReadOnlyList<SqlToken> tokens, ref int i, Func<string, NotSupportedException> refuse)
    {
        if (i >= tokens.Count) throw refuse(SqliteColumnDataLiterals.DefaultWithoutValue);
        if (tokens[i].IsSymbol('('))
        {
            i = Closing(tokens, i, refuse) + 1;
            return;
        }
        var signed = tokens[i].IsSymbol('+') || tokens[i].IsSymbol('-');
        var at = signed ? i + 1 : i;
        if (at >= tokens.Count) throw refuse(SqliteColumnDataLiterals.SignWithoutNumber);
        var end = NumberEnd(tokens, at);
        if (end > at)
        {
            i = end;
            return;
        }
        if (signed) throw refuse(SqliteColumnDataLiterals.SignNotNumber);
        var token = tokens[at];
        if (token.Kind == SqlTokenKind.Symbol) throw refuse(string.Format(CultureInfo.InvariantCulture, SqliteColumnDataLiterals.NotAValue, token.Value));
        i = at + 1;
        // A blob literal is the word X and a text literal, written together.
        if (token.IsWord("X") && i < tokens.Count && tokens[i].Kind == SqlTokenKind.Literal && tokens[i].Start == token.End) i++;
    }

    private static bool Adjacent(IReadOnlyList<SqlToken> tokens, int at) => at < tokens.Count && at > 0 && tokens[at].Start == tokens[at - 1].End;

    private static bool StartsWithDigit(SqlToken token) => token.Kind == SqlTokenKind.Word && token.Value.Length > 0 && char.IsAsciiDigit(token.Value[0]);

    private static bool IsExponent(SqlToken token) =>
        token.Kind == SqlTokenKind.Word && token.Value.Length > 1 && (token.Value[0] is 'e' or 'E') && token.Value.Skip(1).All(char.IsAsciiDigit);

    // Where a number that starts at <at> ends (exclusive), or <at> when no number starts there: digits, a point and
    // digits, or a leading point and digits, and an exponent whose sign the tokenizer split off; a hexadecimal word is one token.
    private static int NumberEnd(IReadOnlyList<SqlToken> tokens, int at)
    {
        var i = at;
        if (tokens[i].IsSymbol('.') && Adjacent(tokens, i + 1) && StartsWithDigit(tokens[i + 1])) i += 2;
        else if (StartsWithDigit(tokens[i]))
        {
            i++;
            if (i < tokens.Count && tokens[i - 1].Value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return i;
            if (i < tokens.Count && tokens[i].IsSymbol('.') && Adjacent(tokens, i))
            {
                i++;
                if (Adjacent(tokens, i) && (StartsWithDigit(tokens[i]) || IsExponent(tokens[i]))) i++;
            }
        }
        else return at;
        var last = tokens[i - 1].Value;
        if (i + 1 < tokens.Count && last.Length > 0 && last[^1] is 'e' or 'E' && !last.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && (tokens[i].IsSymbol('+') || tokens[i].IsSymbol('-')) && Adjacent(tokens, i) && Adjacent(tokens, i + 1) && StartsWithDigit(tokens[i + 1]))
            i += 2;
        return i;
    }

    /// <summary>
    /// ORML-421: whether the type change of <paramref name="change"/> rewrites the stored text of the column (its declared
    /// type or its decimal rules). A change that does not (an integer made wider, a uuid made text) keeps the storage class
    /// and the affinity, so the objects that read the column read the same values afterwards and nothing is refused.
    /// </summary>
    internal static bool RewritesType(TableDefinition definition, AlterColumn change, SqliteProvider provider, string where) =>
        change.To is { } to && ChangeType(Split(definition, where), change.From, to, provider, definition.Name!, where);

    /// <summary>
    /// The stored text of one column after the change of <paramref name="change"/>: the definition as stored when the
    /// change alters nothing in it, else the definition with only the clauses of the change replaced, removed or added.
    /// </summary>
    internal static string Edit(TableDefinition definition, AlterColumn change, SqliteProvider provider, string where)
    {
        var parts = Split(definition, where);
        if (parts.IsGenerated) throw new NotSupportedException($"{where} is a generated column; SQLite cannot change its type, default or nullability here.");
        Guard(parts, change.From, definition.Name!, provider, where);
        var changed = false;
        if (change.To is { } to) changed |= ChangeType(parts, change.From, to, provider, definition.Name!, where);
        // A rule of the column's own is written against the old type: when the type is rewritten SQLite would go on checking
        // it against the new one (a number compared as text), where PostgreSQL refuses the change. The decimal rules the
        // library writes are the only ones a type change may rewrite; the message does not repeat the stored text, which
        // may hold a default value.
        if (changed && parts.Clauses.Any(c => c.Kind == ColumnClauseKind.Check && !IsDecimalBound(c)))
            throw new NotSupportedException(string.Format(CultureInfo.InvariantCulture, SqliteColumnDataLiterals.ReadBy, where, SqliteColumnDataLiterals.OwnRule));
        if (change.DropDefault) changed |= RemoveDefaults(parts);
        if (change.Default is { } value) changed |= SetDefault(parts, value, provider);
        if (change.Nullable is { } nullable) changed |= nullable ? DropNotNull(parts) : SetNotNull(parts, provider);
        return changed ? parts.Render() : definition.Text;
    }

    // The stated current type must be what the stored text says: its declared type and, for a decimal, its two clauses.
    // SQLite keeps Uuid, Text, Timestamp, Date and Json all as text and Int32 and Int64 both as integer, so this tells
    // storage classes apart and a decimal from the other text kinds, not those kinds from each other.
    private static void Guard(ColumnParts parts, TypeRef? from, string name, SqliteProvider provider, string where)
    {
        if (from is null) return;
        var expected = Probe(new ColumnDef(name, from), provider, where);
        if (string.Equals(parts.Type, expected.Type, StringComparison.OrdinalIgnoreCase) && DecimalBound(parts).SequenceEqual(DecimalBound(expected), StringComparer.Ordinal)) return;
        // The message names the column and the stated type only: the stored type and clause text may hold a value.
        throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, SqliteColumnDataLiterals.StaleType, where, AlterColumnRules.Name(from)));
    }

    // The decimal clauses of a column by what they are (kind and detail, in any case and order), not by how they were
    // written: a quoted collation name, a CONSTRAINT prefix or other spacing is the same clause.
    private static string[] DecimalBound(ColumnParts parts) =>
        [.. parts.Clauses.Where(DecimalClause).Select(c => c.Kind + ":" + (c.Kind == ColumnClauseKind.Collate ? AsciiLower(c.Detail) : c.Detail)).Order(StringComparer.Ordinal)];

    private static bool ChangeType(ColumnParts parts, TypeRef? from, TypeRef to, SqliteProvider provider, string name, string where)
    {
        var probe = Probe(new ColumnDef(name, to), provider, where);
        var changed = false;
        if (!string.Equals(parts.Type, probe.Type, StringComparison.OrdinalIgnoreCase))
        {
            parts.Type = probe.Type;
            changed = true;
        }
        var bound = probe.Clauses.Where(DecimalClause).ToList();
        var old = parts.Clauses.Where(DecimalClause).ToList();
        if (from is { Kind: ColumnType.Decimal } || old.Count > 0)
        {
            if (old.Select(c => c.Text).SequenceEqual(bound.Select(c => c.Text), StringComparer.Ordinal)) return changed;
            var at = old.Count > 0 ? parts.Clauses.IndexOf(old[0]) : 0;
            parts.Clauses.RemoveAll(old.Contains);
            parts.Clauses.InsertRange(Math.Min(at, parts.Clauses.Count), bound);
            return true;
        }
        if (bound.Count == 0) return changed;
        parts.Clauses.InsertRange(0, bound);
        return true;
    }

    private static bool IsDecimalBound(ColumnClause clause) =>
        clause.Kind == ColumnClauseKind.Collate && string.Equals(clause.Detail, SqliteDecimal.Collation, StringComparison.OrdinalIgnoreCase)
        || clause.Kind == ColumnClauseKind.Check && clause.Detail.Split(' ').Contains(SqliteDecimal.FitsFunction, StringComparer.OrdinalIgnoreCase);

    private static bool RemoveDefaults(ColumnParts parts) => parts.Clauses.RemoveAll(c => c.Kind == ColumnClauseKind.Default) > 0;

    private static bool SetDefault(ColumnParts parts, Node value, SqliteProvider provider)
    {
        var written = Probe(new ColumnDef("c", new TypeRef(ColumnType.Text), true, false, value), provider, SqliteColumnDataLiterals.NewDefault).Clauses.Single(c => c.Kind == ColumnClauseKind.Default);
        var existing = parts.Clauses.Where(c => c.Kind == ColumnClauseKind.Default).ToList();
        if (existing.Count == 1 && string.Equals(existing[0].Text, written.Text, StringComparison.Ordinal)) return false;
        parts.Clauses.RemoveAll(existing.Contains);
        parts.Clauses.Add(written);
        return true;
    }

    private static bool SetNotNull(ColumnParts parts, SqliteProvider provider)
    {
        if (parts.Clauses.Any(c => c.Kind == ColumnClauseKind.NotNull)) return false;
        parts.Clauses.RemoveAll(c => c.Kind == ColumnClauseKind.Null);
        var clause = Probe(new ColumnDef("c", new TypeRef(ColumnType.Text), false), provider, SqliteColumnDataLiterals.NewRule).Clauses.Single(c => c.Kind == ColumnClauseKind.NotNull);
        var before = parts.Clauses.FindIndex(c => c.Kind is ColumnClauseKind.PrimaryKey or ColumnClauseKind.Generated or ColumnClauseKind.Default);
        parts.Clauses.Insert(before < 0 ? parts.Clauses.Count : before, clause);
        return true;
    }

    private static bool DropNotNull(ColumnParts parts) => parts.Clauses.RemoveAll(c => c.Kind == ColumnClauseKind.NotNull) > 0;

    // The clauses the serializer writes for a column definition, split by the same rules, so the type, the decimal
    // clauses and the default of an edit come from the one writer that creates a column.
    private static ColumnParts Probe(ColumnDef column, SqliteProvider provider, string where)
    {
        var text = provider.CreateSerializer().Fragment(column);
        var table = SqliteSqlText.ParseTable(SqliteColumnDataLiterals.ProbePrefix + text + SqliteColumnDataLiterals.ProbeSuffix);
        return Split(table.Definitions[0], where);
    }
}
