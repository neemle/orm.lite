using System.Globalization;

namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// ORML-421: the one scan of everything a SQLite table rebuild keeps as stored that can read a column. A rebuild copies
/// the rows and then puts the table's other definitions, its indexes, its views and its triggers back as they were written,
/// so SQLite reads them again under the new type of a changed column, where PostgreSQL refuses the change: a CHECK rule, a
/// generated column, a partial-index predicate or an index key expression, a view or a trigger that reads the column, and a
/// foreign key that joins it would all go on running against values of another storage class. A type change that rewrites
/// the stored type is therefore refused by name, before any statement is planned, when any of them reads the column; a plain
/// index key on the column itself is not a reader (the rebuild writes it again over the new values), and the history
/// triggers the library writes again are not either. What cannot be read is refused too (fail closed), and no message
/// repeats stored text, which may hold a default value. The reading is token based: a name counts when it stands as a name
/// and is not directly followed by an opening parenthesis (a function), so a comment never counts. A single-quoted string counts
/// as a name too, because SQLite takes one wherever a name is expected (t.'a', USING ('a'), FROM 't', UPDATE OF 'a'): a literal
/// equal to the column or the table is refused even as a plain value (over-refusal), one that equals neither never is. Names are
/// compared with the ASCII fold of SQLite, so a column and its twin of another non-ASCII case are two names. A
/// column of another table of the same name in a view or a trigger is refused as well. A view or a trigger over the table that
/// holds the word NATURAL is refused too, because a NATURAL join reads every column of the same name without spelling it.
/// What is guaranteed is that every reader this scan knows is refused, and that the scan errs towards refusing; a reader it
/// cannot see through the text (a virtual table that reads through its option text) is outside it.
/// </summary>
internal static class SqliteColumnReaders
{
    internal static void Refuse(string table, string column, string where, RebuildScope scope)
    {
        RefuseInDefinitions(scope.Edit.Originals, column, where);
        foreach (var index in scope.Found.Indexes) RefuseIndex(index, column, where);
        foreach (var view in scope.Found.Views) RefuseText(view, SqliteColumnDataLiterals.ViewReader, SqliteColumnDataLiterals.ViewNaturalReader, table, true, column, where);
        foreach (var trigger in scope.Found.Own.Where(t => !scope.Owned.Contains(t.Name)))
            RefuseText(trigger, SqliteColumnDataLiterals.TriggerReader, SqliteColumnDataLiterals.TriggerNaturalReader, table, false, column, where);
        foreach (var trigger in scope.Found.Dependent)
            RefuseText(trigger, SqliteColumnDataLiterals.TriggerReader, SqliteColumnDataLiterals.TriggerNaturalReader, table, true, column, where);
        foreach (var other in scope.Objects.Where(o => o.Type == SqliteDataLiterals.TableType)) RefuseReferences(other, table, column, where);
    }

    /// <summary>The table's own definitions: a CHECK or a generated column of another column, and a foreign key of the column.</summary>
    internal static void RefuseInDefinitions(IEnumerable<TableDefinition> definitions, string column, string where)
    {
        foreach (var definition in definitions)
        {
            var tokens = definition.Tokens;
            if (definition.Kind == DefinitionKind.Column && definition.Name is not null && SqliteNames.Same(definition.Name, column))
            {
                if (tokens.Any(t => t.IsWord("REFERENCES"))) throw Reader(where, SqliteColumnDataLiterals.ForeignKeyOwn);
                continue;
            }
            var depth = 0;
            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].IsSymbol('(')) depth++;
                else if (tokens[i].IsSymbol(')')) depth--;
                else if (depth == 0 && tokens[i].IsWord("FOREIGN"))
                {
                    var open = i + 2;
                    if (open >= tokens.Count || !tokens[i + 1].IsWord("KEY") || !tokens[open].IsSymbol('(')) throw Unreadable(where, SqliteColumnDataLiterals.ForeignKeyOwn);
                    var close = Matching(tokens, open);
                    if (close < 0) throw Unreadable(where, SqliteColumnDataLiterals.ForeignKeyOwn);
                    if (ReadsColumn(tokens, open + 1, close, column)) throw Reader(where, SqliteColumnDataLiterals.ForeignKeyOwn);
                    i = close;
                }
                else if (depth == 0 && (tokens[i].IsWord("CHECK") || tokens[i].IsWord("AS")))
                {
                    var reader = tokens[i].IsWord("AS")
                        ? string.Format(CultureInfo.InvariantCulture, SqliteColumnDataLiterals.GeneratedReader, definition.Name)
                        : SqliteColumnDataLiterals.TableRule;
                    var open = i + 1;
                    if (open >= tokens.Count || !tokens[open].IsSymbol('(')) throw Unreadable(where, reader);
                    var close = Matching(tokens, open);
                    if (close < 0) throw Unreadable(where, reader);
                    if (ReadsColumn(tokens, open + 1, close, column)) throw Reader(where, reader);
                    i = close;
                }
            }
        }
    }

    // The key terms and the predicate of an index; a term that is the bare name of a column, with at most a collation and
    // a direction, is rebuilt with the table and reads nothing.
    private static void RefuseIndex(SchemaObject index, string column, string where)
    {
        var reader = string.Format(CultureInfo.InvariantCulture, SqliteColumnDataLiterals.IndexReader, index.Name);
        var tokens = SqliteSqlText.Tokenize(index.Sql);
        var on = tokens.ToList().FindIndex(t => t.IsWord("ON"));
        var open = on < 0 ? -1 : tokens.ToList().FindIndex(on, t => t.IsSymbol('('));
        var close = open < 0 ? -1 : Matching(tokens, open);
        if (close < 0) throw Unreadable(where, reader);
        var from = open + 1;
        var depth = 0;
        for (var i = from; i <= close; i++)
        {
            if (tokens[i].IsSymbol('(')) depth++;
            else if (tokens[i].IsSymbol(')') && i < close) depth--;
            else if (i == close || depth == 0 && tokens[i].IsSymbol(','))
            {
                if (!PlainKey(tokens, from, i) && ReadsColumn(tokens, from, i, column)) throw Reader(where, reader);
                from = i + 1;
            }
        }
        var predicate = tokens.ToList().FindIndex(close + 1, t => t.IsWord("WHERE"));
        if (predicate >= 0 && ReadsColumn(tokens, predicate + 1, tokens.Count, column)) throw Reader(where, reader);
    }

    private static bool PlainKey(IReadOnlyList<SqlToken> tokens, int from, int to)
    {
        if (from >= to || tokens[from].Kind is not (SqlTokenKind.Word or SqlTokenKind.Identifier)) return false;
        var i = from + 1;
        if (i + 1 < to && tokens[i].IsWord("COLLATE")) i += 2;
        if (i < to && (tokens[i].IsWord("ASC") || tokens[i].IsWord("DESC"))) i++;
        return i == to;
    }

    // A view, or a trigger on the table or one that names the table or a view: it reads the column when it names it, selects
    // every column of whatever it reads, or holds the word NATURAL, whose join reads every column of the same name without
    // spelling it. A text that does not name the table is let go before the word is looked for, so only a view or a trigger
    // over the table is refused for it; the table's own triggers are refused for it unconditionally.
    private static void RefuseText(SchemaObject stored, string kind, string natural, string table, bool namesTable, string column, string where)
    {
        var reader = string.Format(CultureInfo.InvariantCulture, kind, stored.Name);
        var tokens = SqliteSqlText.Tokenize(stored.Sql);
        if (tokens.Count == 0) throw Unreadable(where, reader);
        if (namesTable && !tokens.Any(t => t.MayName(table))) return;
        if (ReadsColumn(tokens, 0, tokens.Count, column) || SelectsEveryColumn(tokens)) throw Reader(where, reader);
        if (tokens.Any(t => t.IsWord(SqliteColumnDataLiterals.NaturalWord)))
            throw Reader(where, string.Format(CultureInfo.InvariantCulture, natural, stored.Name));
    }

    private static bool SelectsEveryColumn(IReadOnlyList<SqlToken> tokens)
    {
        for (var i = 1; i < tokens.Count; i++)
        {
            if (!tokens[i].IsSymbol('*')) continue;
            var before = tokens[i - 1];
            if (before.IsWord("SELECT") || before.IsWord("DISTINCT") || before.IsWord("ALL") || before.IsSymbol(',') || before.IsSymbol('.')) return true;
        }
        return false;
    }

    // A foreign key of any table that names the column as the key it joins.
    private static void RefuseReferences(SchemaObject other, string table, string column, string where)
    {
        var tokens = SqliteSqlText.Tokenize(other.Sql);
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (!tokens[i].IsWord("REFERENCES")) continue;
            var at = i + 1;
            if (at + 2 < tokens.Count && tokens[at + 1].IsSymbol('.')) at += 2;
            if (!tokens[at].MayName(table) || at + 1 >= tokens.Count || !tokens[at + 1].IsSymbol('(')) continue;
            var close = Matching(tokens, at + 1);
            var reader = string.Format(CultureInfo.InvariantCulture, SqliteColumnDataLiterals.ForeignKeyOf, other.Name);
            if (close < 0) throw Unreadable(where, reader);
            if (ReadsColumn(tokens, at + 2, close, column)) throw Reader(where, reader);
        }
    }

    // The column stands in the tokens as a name that is not the name of a function.
    private static bool ReadsColumn(IReadOnlyList<SqlToken> tokens, int from, int to, string column)
    {
        for (var i = from; i < to; i++)
            if (tokens[i].MayName(column) && !(i + 1 < tokens.Count && tokens[i + 1].IsSymbol('('))) return true;
        return false;
    }

    private static int Matching(IReadOnlyList<SqlToken> tokens, int open)
    {
        var depth = 0;
        for (var i = open; i < tokens.Count; i++)
        {
            if (tokens[i].IsSymbol('(')) depth++;
            else if (tokens[i].IsSymbol(')') && --depth == 0) return i;
        }
        return -1;
    }

    private static NotSupportedException Reader(string where, string reader) =>
        new(string.Format(CultureInfo.InvariantCulture, SqliteColumnDataLiterals.ReadBy, where, reader));

    private static NotSupportedException Unreadable(string where, string reader) =>
        new(string.Format(CultureInfo.InvariantCulture, SqliteColumnDataLiterals.Unreadable, where, reader));
}
