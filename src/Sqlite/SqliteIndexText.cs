namespace Neemle.OrmLite.Sqlite;

// ORML-353 (D1), ORML-409 (C1): the reconcile asks whether the index SQLite stored is the index the declaration
// renders. The two texts are compared as the token lists the SQLite tokenizer reads, so white space and comments
// between tokens stay without meaning (a text another library version or tool wrote is not rebuilt for them), while
// the decoded value of a quoted literal or identifier is compared as it is: a literal that differs by a space, a
// newline or the words IF NOT EXISTS is a different token. The one thing dropped is the clause IF NOT EXISTS, and
// only where it stands directly after the INDEX word of the statement's own head, because SQLite does not keep the
// clause in the stored text and the rendered text carries it.
internal static class SqliteIndexText
{
    private const string Index = "INDEX";

    private static readonly string[] Clause = ["IF", "NOT", "EXISTS"];

    internal static bool Same(string stored, string desired)
    {
        var left = Significant(stored);
        var right = Significant(desired);
        return left.Count == right.Count && left.Zip(right).All(pair => Same(pair.First, pair.Second));
    }

    private static bool Same(SqlToken left, SqlToken right) =>
        left.Kind == right.Kind && string.Equals(left.Value, right.Value, StringComparison.Ordinal);

    private static List<SqlToken> Significant(string sql)
    {
        var tokens = SqliteSqlText.Tokenize(sql).ToList();
        var index = tokens.FindIndex(t => t.IsWord(Index));
        if (index >= 0 && index <= 2 && IsClause(tokens, index + 1)) tokens.RemoveRange(index + 1, Clause.Length);
        return tokens;
    }

    private static bool IsClause(List<SqlToken> tokens, int from) =>
        from + Clause.Length <= tokens.Count
        && Clause.Select((word, i) => tokens[from + i].IsWord(word)).All(same => same);
}
