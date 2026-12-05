using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal static class SchemaCreatedInventory
{
    private const string PostgresProfile = "postgres:schema-diff-v1";

    internal const string SqliteProfile = "sqlite:schema-diff-v1";

    // A namespace and a sequence name, both lowercase identifiers PostgreSQL neither quotes nor truncates.
    private static readonly System.Text.RegularExpressions.Regex Plain = new(
        @"^[a-z_][a-z0-9_]{0,62}\.[a-z_][a-z0-9_]{0,62}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// ORML-120: whether schema diff can create this table with the same identity the migration baseline builds. On
    /// PostgreSQL the identity sequence must get its plain default name, and that name lives beside the tables: a table
    /// that would take the name of a requested identity's sequence, or an identity whose sequence name another requested
    /// table or sequence takes, is not created as asked. SQLite holds an int identity to the int range with a CHECK, an
    /// effect schema diff does not create, so only a long identity table is created there.
    /// </summary>
    internal static bool Creatable(SchemaDesiredTable table, string profile, IReadOnlyList<SchemaDesiredTable> requested) =>
        profile == PostgresProfile ? PostgresCreatable(table, requested)
            : !table.KeyGenerated || table.Columns.Single(c => c.Key).Type == ColumnType.Int64;

    private static bool PostgresCreatable(SchemaDesiredTable table, IReadOnlyList<SchemaDesiredTable> requested)
    {
        var names = requested.Select(t => t.Name)
            .Concat(requested.Where(t => t.KeyGenerated).Select(SequenceName)).ToList();
        if (names.Count(n => n == table.Name) != 1) return false;
        return !table.KeyGenerated || Plain.IsMatch(table.Namespace + "." + SequenceName(table))
            && names.Count(n => n == SequenceName(table)) == 1;
    }

    // PostgreSQL's own name for the sequence of an identity column: <table>_<column>_seq, in the table's namespace.
    private static string SequenceName(SchemaDesiredTable table) =>
        table.Name + "_" + table.Columns.Single(c => c.Key).Column + "_seq";

    // ORML-120: the key column of an int identity the baseline builds on SQLite, "key" integer NOT NULL PRIMARY KEY
    // AUTOINCREMENT CHECK ("key" <= 2147483647), as the token stream SQLite's observer fingerprints: each entry is a
    // token's kind and its text, {0} standing for the column name.
    private static readonly string[] SqliteIntRangeTokens =
    [
        "Identifier {0}", "Word integer", "Word NOT", "Word NULL", "Word PRIMARY", "Word KEY", "Word AUTOINCREMENT",
        "Word CHECK", "Symbol (", "Identifier {0}", "Symbol <", "Symbol =", "Word 2147483647", "Symbol )",
    ];

    /// <summary>ORML-120: the digest SQLite's observer reports for the key column of a baseline int identity.</summary>
    internal static string SqliteIntRange(string column) => SchemaLocalRoles.Digest(SqliteIntRangeTokens
        .Select(t => t.Split(' ', 2)).SelectMany(t => new[] { t[0], t[1] == "{0}" ? column : t[1] }).ToArray());

    internal static SchemaObservedTableFacts Facts(SchemaDesiredTable table, string profile)
    {
        if (profile == "postgres:schema-diff-v1") return Postgres(table);
        if (profile == "sqlite:schema-diff-v1") return Sqlite(table);
        throw new SchemaDiffException(SchemaDiffError.UnsupportedProvider);
    }

    private static SchemaObservedTableFacts Postgres(SchemaDesiredTable table)
    {
        var constraints = new List<SchemaObjectStamp>(); var indexes = new List<SchemaObjectStamp>();
        var dependent = new List<SchemaObjectStamp> { SchemaLocalRoles.RowType() };
        if (table.Columns.Any(c => c.Type == ColumnType.Text)) dependent.Add(SchemaLocalRoles.Toast());
        foreach (var column in table.Columns)
        {
            if (!column.Nullable || column.Key) constraints.Add(SchemaLocalRoles.Constraint(table.Name, column, "nn"));
            if (column.Key)
            {
                constraints.Add(SchemaLocalRoles.Constraint(table.Name, column, "pk"));
                indexes.Add(SchemaLocalRoles.Index(table.Name, column));
            }
            if (SchemaPhysicalTypes.Default(column) != SchemaDefaultKind.None)
                dependent.Add(SchemaLocalRoles.Default(column.Column));
        }
        dependent.AddRange(constraints.Select(SchemaLocalRoles.ConstraintDependency));
        if (table.KeyGenerated) dependent.Add(Identity(table));
        return new(Known(indexes), Known(constraints), Known([]), Known(dependent)) { ForeignKeys = NoKeys() };
    }

    // ORML-120: the identity sequence as PostgreSQL reports it, an internal dependency on the key column's position.
    private static SchemaObjectStamp Identity(SchemaDesiredTable table)
    {
        var sequence = table.Namespace + "." + SequenceName(table);
        var position = table.Columns.TakeWhile(c => !c.Key).Count() + 1;
        return new("dependent-external:i", "sequence:" + sequence, SchemaDiffCanonical.Hash(sequence + ":"
            + position.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static SchemaObservedTableFacts Sqlite(SchemaDesiredTable table)
    {
        var key = table.Columns.SingleOrDefault(c => c.Key);
        var indexes = new List<SchemaObjectStamp>();
        if (key is not null && key.Type is not (ColumnType.Int32 or ColumnType.Int64))
            indexes.Add(new("index:pk", "sqlite_autoindex_" + table.Name + "_1",
                SchemaLocalRoles.Digest("sqlite-primary-index-v1", key.Column)));
        return new(Known(indexes), Known([]), Known([]), Known([])) { ForeignKeys = NoKeys() };
    }

    // A table the diff creates is a plain table: it has no foreign key (a model table with a declared key is refused).
    internal static SchemaFact<IReadOnlyList<SchemaObservedForeignKey>> NoKeys() =>
        SchemaFact<IReadOnlyList<SchemaObservedForeignKey>>.Known([]);

    private static SchemaFact<IReadOnlyList<SchemaObjectStamp>> Known(IReadOnlyList<SchemaObjectStamp> stamps) =>
        SchemaFact<IReadOnlyList<SchemaObjectStamp>>.Known(stamps);
}
