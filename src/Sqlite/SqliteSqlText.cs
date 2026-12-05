using System.Text;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

internal enum SqlTokenKind
{
    Word,
    Identifier,
    Literal,
    Symbol,
}

internal readonly record struct SqlToken(SqlTokenKind Kind, int Start, int End, string Value)
{
    internal bool IsWord(string word) => Kind == SqlTokenKind.Word && SqliteNames.Same(Value, word);

    internal bool IsSymbol(char symbol) => Kind == SqlTokenKind.Symbol && Value.Length == 1 && Value[0] == symbol;

    // ORML-437: names are compared as SQLite compares them, the ASCII letters folded and nothing else.
    internal bool Names(string name) =>
        Kind is SqlTokenKind.Word or SqlTokenKind.Identifier && SqliteNames.Same(Value, name);

    // ORML-436: SQLite takes a single-quoted string wherever a plain name is expected (t.'a', USING ('a'), FROM 't',
    // new.'a', UPDATE OF 'a', FOREIGN KEY ('a'), REFERENCES t('a')), so a text literal may be a name. The reader scan counts
    // it as one, which can only refuse more; the other users of the text keep Names, which a literal never matches.
    internal bool MayName(string name) => Kind != SqlTokenKind.Symbol && SqliteNames.Same(Value, name);
}

internal enum DefinitionKind
{
    Column,
    Constraint,
}

internal sealed record TableDefinition(string Text, DefinitionKind Kind, string? Name, IReadOnlyList<SqlToken> Tokens);

internal sealed record ParsedTable(IReadOnlyList<TableDefinition> Definitions, string Tail);

internal sealed record ForeignKeyText(
    string? Name, IReadOnlyList<string> Columns, string ReferencedTable, IReadOnlyList<string> ReferencedColumns,
    ReferentialAction OnDelete, ReferentialAction OnUpdate);

internal static class SqliteSqlText
{
    internal static IReadOnlyList<SqlToken> Tokenize(string sql)
    {
        var tokens = new List<SqlToken>();
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (c is ' ' or '\t' or '\n' or '\f' or '\r')
            {
                i++;
            }
            else if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] != '\n') i++;
            }
            else if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? sql.Length : end + 2;
            }
            else if (c is '"' or '`')
            {
                tokens.Add(Quoted(sql, ref i, c, c, SqlTokenKind.Identifier));
            }
            else if (c == '[')
            {
                tokens.Add(Quoted(sql, ref i, '[', ']', SqlTokenKind.Identifier));
            }
            else if (c == '\'')
            {
                tokens.Add(Quoted(sql, ref i, '\'', '\'', SqlTokenKind.Literal));
            }
            else if (IsNameCharacter(c))
            {
                var start = i;
                while (i < sql.Length && IsNameCharacter(sql[i])) i++;
                tokens.Add(new SqlToken(SqlTokenKind.Word, start, i, sql[start..i]));
            }
            else
            {
                tokens.Add(new SqlToken(SqlTokenKind.Symbol, i, i + 1, c.ToString()));
                i++;
            }
        }
        return tokens;
    }

    // ORML-390: as SQLite's own tokenizer reads it, white space is the five ASCII white space characters and a name is made of
    // ASCII letters and digits, the underscore, the dollar sign and every character above ASCII, whatever Unicode calls it.
    private static bool IsNameCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '$' || c >= '\u0080';

    private static SqlToken Quoted(string sql, ref int i, char open, char close, SqlTokenKind kind)
    {
        var start = i++;
        var value = new StringBuilder();
        while (i < sql.Length)
        {
            if (sql[i] == close)
            {
                if (close != ']' && i + 1 < sql.Length && sql[i + 1] == close)
                {
                    value.Append(close);
                    i += 2;
                    continue;
                }
                i++;
                return new SqlToken(kind, start, i, value.ToString());
            }
            value.Append(sql[i++]);
        }
        return new SqlToken(kind, start, i, value.ToString());
    }

    internal static ParsedTable ParseTable(string sql)
    {
        var tokens = Tokenize(sql);
        var open = -1;
        for (var i = 0; i < tokens.Count; i++)
            if (tokens[i].IsSymbol('(')) { open = i; break; }
        if (open < 0) throw new InvalidOperationException("the stored table definition has no column list.");

        var definitions = new List<TableDefinition>();
        var depth = 0;
        var begin = open + 1;
        var close = -1;
        for (var i = open; i < tokens.Count; i++)
        {
            if (tokens[i].IsSymbol('(')) depth++;
            else if (tokens[i].IsSymbol(')'))
            {
                depth--;
                if (depth == 0)
                {
                    definitions.Add(Define(sql, tokens, begin, i));
                    close = i;
                    break;
                }
            }
            else if (depth == 1 && tokens[i].IsSymbol(','))
            {
                definitions.Add(Define(sql, tokens, begin, i));
                begin = i + 1;
            }
        }
        if (close < 0) throw new InvalidOperationException("the stored table definition has an unbalanced column list.");
        return new ParsedTable(definitions, sql[tokens[close].End..].Trim());
    }

    private static TableDefinition Define(string sql, IReadOnlyList<SqlToken> tokens, int from, int to)
    {
        var own = tokens.Skip(from).Take(to - from).ToList();
        if (own.Count == 0) throw new InvalidOperationException("the stored table definition holds an empty definition.");
        var text = sql[own[0].Start..own[^1].End];
        var head = own[0];
        if (head.IsWord("CONSTRAINT"))
            return new TableDefinition(text, DefinitionKind.Constraint, own.Count > 1 ? own[1].Value : null, own);
        if (head.IsWord("PRIMARY") || head.IsWord("UNIQUE") || head.IsWord("CHECK") || head.IsWord("FOREIGN"))
            return new TableDefinition(text, DefinitionKind.Constraint, null, own);
        return new TableDefinition(text, DefinitionKind.Column, head.Value, own);
    }

    internal static bool IsForeignKey(TableDefinition definition)
    {
        var tokens = definition.Tokens;
        var start = definition.Name is null ? 0 : 2;
        return definition.Kind == DefinitionKind.Constraint && tokens.Count > start + 1
            && tokens[start].IsWord("FOREIGN") && tokens[start + 1].IsWord("KEY");
    }

    // ORML-277: the kind of a NAMED table-level constraint, from the first word after its name. A definition with no name, a
    // column and a word the four kinds do not start with read as null.
    internal static CatalogConstraintKind? KindOf(TableDefinition definition)
    {
        var tokens = definition.Tokens;
        if (definition.Kind != DefinitionKind.Constraint || definition.Name is null || tokens.Count < 3) return null;
        var word = tokens[2];
        if (word.IsWord("PRIMARY")) return CatalogConstraintKind.PrimaryKey;
        if (word.IsWord("UNIQUE")) return CatalogConstraintKind.Unique;
        if (word.IsWord("CHECK")) return CatalogConstraintKind.Check;
        return word.IsWord("FOREIGN") ? CatalogConstraintKind.ForeignKey : null;
    }

    // ORML-277: every NAMED constraint a stored definition carries and what kind it is: the one name of a table-level
    // constraint, and each CONSTRAINT <name> clause written inline on a column (PRIMARY KEY, UNIQUE, CHECK or REFERENCES at
    // the top level of the column's own text, so a clause inside a CHECK expression is not one). A NOT NULL, DEFAULT or COLLATE
    // clause may carry a name too and is no kind of the four, so it is not listed.
    internal static IEnumerable<(string Name, CatalogConstraintKind Kind)> NamedConstraints(TableDefinition definition)
    {
        if (definition.Kind == DefinitionKind.Constraint)
        {
            if (definition.Name is { } own && KindOf(definition) is { } kind) yield return (own, kind);
            yield break;
        }
        var tokens = definition.Tokens;
        var depth = 0;
        for (var i = 1; i < tokens.Count; i++)
        {
            if (tokens[i].IsSymbol('(')) depth++;
            else if (tokens[i].IsSymbol(')')) depth--;
            else if (depth == 0 && tokens[i].IsWord("CONSTRAINT") && i + 2 < tokens.Count
                && tokens[i + 1].Kind != SqlTokenKind.Symbol && InlineKind(tokens[i + 2]) is { } inline)
                yield return (tokens[i + 1].Value, inline);
        }
    }

    private static CatalogConstraintKind? InlineKind(SqlToken word)
    {
        if (word.IsWord("PRIMARY")) return CatalogConstraintKind.PrimaryKey;
        if (word.IsWord("UNIQUE")) return CatalogConstraintKind.Unique;
        if (word.IsWord("CHECK")) return CatalogConstraintKind.Check;
        return word.IsWord("REFERENCES") ? CatalogConstraintKind.ForeignKey : null;
    }

    // ORML-277: whether the text after the column list says WITHOUT ROWID, as SQLite reads it: two words, any white space.
    internal static bool IsWithoutRowid(string tail)
    {
        var tokens = Tokenize(tail);
        for (var i = 0; i + 1 < tokens.Count; i++)
            if (tokens[i].IsWord(SqliteDataLiterals.WithoutKeyword) && tokens[i + 1].IsWord(SqliteDataLiterals.RowidKeyword)) return true;
        return false;
    }

    // ORML-359, ORML-433: the REFERENCES word at the top level of a definition (not inside a CHECK expression), from a
    // given token on; -1 when there is none.
    internal static int IndexOfReferences(IReadOnlyList<SqlToken> tokens, int from)
    {
        var depth = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].IsSymbol('(')) depth++;
            else if (tokens[i].IsSymbol(')')) depth--;
            else if (i >= from && depth == 0 && tokens[i].IsWord("REFERENCES")) return i;
        }
        return -1;
    }

    // ORML-359, ORML-433: the one definition of a plain key on SQLite, a key whose clauses a declaration can state.
    // The text after the REFERENCES word says MATCH, or says DEFERRABLE not preceded by NOT, and then it is not plain.
    // The first of the two found, as written, or null for a plain key. The schema observation and the conversion
    // both read it here.
    internal static string? NotPlainProperty(IReadOnlyList<SqlToken> tokens, int references)
    {
        var i = references + 2;
        // The referenced column list is names, not clauses: a column SQLite lets a name be, such as match, is no MATCH.
        if (i < tokens.Count && tokens[i].IsSymbol('('))
        {
            while (i < tokens.Count && !tokens[i].IsSymbol(')')) i++;
            i++;
        }
        for (; i < tokens.Count; i++)
        {
            if (tokens[i].IsWord("MATCH")) return "MATCH";
            if (tokens[i].IsWord("DEFERRABLE") && !tokens[i - 1].IsWord("NOT")) return "DEFERRABLE";
        }
        return null;
    }

    internal static ForeignKeyText ParseForeignKey(TableDefinition definition)
    {
        var tokens = definition.Tokens;
        var i = definition.Name is null ? 2 : 4;
        var columns = List(tokens, ref i);
        while (i < tokens.Count && !tokens[i].IsWord("REFERENCES")) i++;
        i++;
        var table = tokens[i++].Value;
        var referenced = i < tokens.Count && tokens[i].IsSymbol('(') ? List(tokens, ref i) : [];
        var onDelete = ReferentialAction.NoAction;
        var onUpdate = ReferentialAction.NoAction;
        for (; i < tokens.Count; i++)
        {
            if (!tokens[i].IsWord("ON") || i + 2 >= tokens.Count) continue;
            var action = Action(tokens, i + 2);
            if (tokens[i + 1].IsWord("DELETE")) onDelete = action;
            else if (tokens[i + 1].IsWord("UPDATE")) onUpdate = action;
        }
        return new ForeignKeyText(definition.Name, columns, table, referenced, onDelete, onUpdate);
    }

    internal static ForeignKeyText? TryParseForeignKey(TableDefinition definition)
    {
        try
        {
            return ParseForeignKey(definition);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    internal static ReferentialAction Action(IReadOnlyList<SqlToken> tokens, int at)
    {
        var first = tokens[at];
        if (first.IsWord("CASCADE")) return ReferentialAction.Cascade;
        if (first.IsWord("RESTRICT")) return ReferentialAction.Restrict;
        if (first.IsWord("NO")) return ReferentialAction.NoAction;
        if (first.IsWord("SET") && at + 1 < tokens.Count && tokens[at + 1].IsWord("NULL")) return ReferentialAction.SetNull;
        throw new NotSupportedException("the referential action in the stored table definition is not one the library models (it is SET DEFAULT or unknown).");
    }

    internal static ReferentialAction ActionOf(string text) => text.ToUpperInvariant() switch
    {
        "CASCADE" => ReferentialAction.Cascade,
        "RESTRICT" => ReferentialAction.Restrict,
        SqliteDataLiterals.NoAction => ReferentialAction.NoAction,
        SqliteDataLiterals.SetNull => ReferentialAction.SetNull,
        _ => throw new NotSupportedException($"the referential action '{text}' is not one the library models."),
    };

    private static List<string> List(IReadOnlyList<SqlToken> tokens, ref int i)
    {
        var names = new List<string>();
        while (i < tokens.Count && !tokens[i].IsSymbol('(')) i++;
        i++;
        for (; i < tokens.Count && !tokens[i].IsSymbol(')'); i++)
            if (tokens[i].Kind is SqlTokenKind.Word or SqlTokenKind.Identifier) names.Add(tokens[i].Value);
        i++;
        return names;
    }

    internal static bool MentionsInKeysOrPredicate(string indexSql, string column)
    {
        var depth = 0;
        var seenWhere = false;
        foreach (var token in Tokenize(indexSql))
        {
            if (token.IsSymbol('(')) depth++;
            else if (token.IsSymbol(')')) depth--;
            else if (depth == 0 && token.IsWord("WHERE")) seenWhere = true;
            else if ((depth > 0 || seenWhere) && token.Names(column)) return true;
        }
        return false;
    }

    internal static bool Mentions(string sql, string name) => Tokenize(sql).Any(t => t.Names(name));
}
