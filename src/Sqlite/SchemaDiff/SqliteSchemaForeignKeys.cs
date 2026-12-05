using Data = global::Neemle.OrmLite.Sqlite.SqliteSchemaDataLiterals;
namespace Neemle.OrmLite.Sqlite;

// ORML-359: the foreign keys of a table. The structure comes from pragma_foreign_key_list (its rows are grouped by key
// id, ordered by position); the pragma reports no constraint name and no DEFERRABLE or MATCH clause, so those come from
// the table's own CREATE text, paired to a key by what it joins (the id is no pairing: SQLite numbers keys in reverse
// order of declaration). A key the text cannot be attributed to, or a target named without its columns, is not guessed.
internal static class SqliteSchemaForeignKeys
{
    private const int Id = 0, Seq = 1, Target = 2, From = 3, To = 4, OnUpdate = 5, OnDelete = 6;

    internal static async Task<SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>> ReadAsync(SqliteSchemaRead read,
        string table, ParsedTable? definition, CancellationToken ct)
    {
        var rows = await read.RowsAsync(Data.ForeignKeys, SqliteSchemaRead.Parameter("table", table),
            read.Request.Target.Limits.MaxCatalogObjects, ct);
        var fact = Map(rows, definition);
        if (fact.Knowledge == SchemaKnowledge.Known)
            foreach (var _ in fact.GetKnown()) read.Object();
        return fact;
    }

    internal static SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> Map(IReadOnlyList<object?[]> rows,
        ParsedTable? definition)
    {
        if (definition is null) return Unknown("table-definition");
        var declared = Declared(definition);
        var keys = new List<SchemaObservedForeignKey>();
        foreach (var group in rows.GroupBy(r => Number(r[Id])))
        {
            var key = One(group.OrderBy(r => Number(r[Seq])).ToArray(), declared, out var refusal);
            if (key is null) return refusal!;
            keys.Add(key);
        }
        return SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Known(keys);
    }

    private static long Number(object? value) =>
        Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);

    // One key from its pragma rows (one per column, in position order) and the clauses of the text that write the keys;
    // null, with the fact to report, when the key cannot be stated.
    private static SchemaObservedForeignKey? One(object?[][] parts, IReadOnlyList<Written> declared,
        out SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>? refusal)
    {
        refusal = null;
        var onDelete = Action(parts[0][OnDelete]);
        var onUpdate = Action(parts[0][OnUpdate]);
        var columns = parts.Select(r => (string)r[From]!).ToArray();
        var table = (string)parts[0][Target]!;
        var targets = parts.Select(r => r[To] as string).ToArray();
        if (targets.Any(t => t is null)) refusal = Unsupported("implicit-key-target");
        else if (onDelete is null || onUpdate is null) refusal = Unsupported("key-action");
        var text = declared.Where(d => Joins(d, columns, table, targets!)).ToArray();
        if (refusal is null && text.Length == 0) refusal = Unknown("foreign-key-definition");
        if (refusal is not null) return null;
        return new(text.Length == 1 ? text[0].Name : null, columns, new(null, table, targets!),
            new(onDelete!.Value, onUpdate!.Value, text.All(d => d.Plain)));
    }

    private static SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> Unknown(string reason) =>
        SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Unknown(reason);

    private static SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> Unsupported(string reason) =>
        SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Unsupported(reason);

    private static SchemaForeignKeyAction? Action(object? text) => ((string?)text)?.ToUpperInvariant() switch
    {
        SqliteDataLiterals.NoAction => SchemaForeignKeyAction.NoAction,
        "RESTRICT" => SchemaForeignKeyAction.Restrict,
        "CASCADE" => SchemaForeignKeyAction.Cascade,
        SqliteDataLiterals.SetNull => SchemaForeignKeyAction.SetNull,
        Data.SetDefault => SchemaForeignKeyAction.SetDefault,
        _ => null,
    };

    private static bool Joins(Written key, string[] columns, string table, string[] targets) =>
        Same(key.Columns, columns) && SqliteNames.Same(key.Table, table) && Same(key.Targets, targets);

    private static bool Same(IReadOnlyList<string> left, IReadOnlyList<string> right) =>
        left.Count == right.Count && left.Zip(right).All(p => SqliteNames.Same(p.First, p.Second));

    private sealed record Written(string? Name, IReadOnlyList<string> Columns, string Table,
        IReadOnlyList<string> Targets, bool Plain);

    // Every foreign key the CREATE text writes: a table-level FOREIGN KEY clause and a REFERENCES clause on a column.
    private static List<Written> Declared(ParsedTable definition)
    {
        var written = new List<Written>();
        foreach (var d in definition.Definitions)
        {
            var tokens = d.Tokens;
            if (SqliteSqlText.IsForeignKey(d))
            {
                var open = Enumerable.Range(0, tokens.Count).FirstOrDefault(i => tokens[i].IsSymbol('('));
                var references = IndexOfReferences(tokens, 0);
                if (open > 0 && references > open)
                    written.Add(Clause(d.Name, Names(tokens, open), tokens, references));
            }
            else if (d.Kind == DefinitionKind.Column)
                for (var at = IndexOfReferences(tokens, 1); at > 0; at = IndexOfReferences(tokens, at + 1))
                    written.Add(Clause(Constraint(tokens, at), [d.Name!], tokens, at));
        }
        return written;
    }

    // The REFERENCES word at the top level of a definition (not inside a CHECK expression), from a given token on.
    private static int IndexOfReferences(IReadOnlyList<SqlToken> tokens, int from)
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

    private static string? Constraint(IReadOnlyList<SqlToken> tokens, int references) =>
        references >= 2 && tokens[references - 2].IsWord("CONSTRAINT")
            && tokens[references - 1].Kind != SqlTokenKind.Symbol ? tokens[references - 1].Value : null;

    private static Written Clause(string? name, IReadOnlyList<string> columns, IReadOnlyList<SqlToken> tokens,
        int references)
    {
        var table = references + 1 < tokens.Count ? tokens[references + 1].Value : "";
        var open = references + 2;
        var targets = open < tokens.Count && tokens[open].IsSymbol('(') ? Names(tokens, open) : [];
        var plain = true;
        for (var i = references + 2; i < tokens.Count; i++)
            if (tokens[i].IsWord("MATCH") || tokens[i].IsWord("DEFERRABLE") && !tokens[i - 1].IsWord("NOT"))
                plain = false;
        return new(name, columns, table, targets, plain);
    }

    private static List<string> Names(IReadOnlyList<SqlToken> tokens, int open)
    {
        var names = new List<string>();
        for (var i = open + 1; i < tokens.Count && !tokens[i].IsSymbol(')'); i++)
            if (tokens[i].Kind != SqlTokenKind.Symbol) names.Add(tokens[i].Value);
        return names;
    }
}
