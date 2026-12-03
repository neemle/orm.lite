namespace Neemle.OrmLite;

// ORML-286: the one check of the name of a constraint a builder member is given, shared by every member that names one
// (Unique, AddUniqueConstraint and the members of the constraints that follow). The 63-byte limit is not here: it needs the
// provider and is DeclaredIdentifiers'.
internal static class ConstraintNames
{
    internal static string Require(string? name, string parameter, string member)
    {
        if (name is null) throw new ArgumentNullException(parameter, $"{member}: the constraint name is null.");
        if (name.Length == 0 || string.IsNullOrWhiteSpace(name))
            throw new ArgumentException($"{member}: the constraint name is empty or blank; give it a name.", parameter);
        if (DdlLiterals.TextDefect(name) is { } defect)
            throw new ArgumentException($"{member}: the constraint name holds {defect}.", parameter);
        return name;
    }

    // The table a constraint member names: null is an ArgumentNullException, an empty, blank or untypable name an ArgumentException.
    internal static string RequireTable(string? table, string member)
    {
        if (table is null) throw new ArgumentNullException(nameof(table), $"{member}: the table name is null.");
        if (table.Length == 0 || string.IsNullOrWhiteSpace(table))
            throw new ArgumentException($"{member}: the table name is empty or blank.", nameof(table));
        if (DdlLiterals.TextDefect(table) is { } defect)
            throw new ArgumentException($"{member}: the table name holds {defect}.", nameof(table));
        return table;
    }

    // The columns a key or unique constraint names, read once: a null list is an ArgumentNullException, an empty list an
    // ArgumentException, a null element an ArgumentNullException that names the position, an empty, blank or untypable element an
    // ArgumentException that names the position, and a repeated name (compared exactly: PostgreSQL does) an ArgumentException that
    // names both positions. Returns a copy, so a list the caller changes afterwards changes nothing.
    internal static IReadOnlyList<string> RequireColumns(IReadOnlyList<string>? columns, string parameter, string member)
    {
        ArgumentNullException.ThrowIfNull(columns, parameter);
        if (columns.Count == 0) throw new ArgumentException($"{member} needs at least one column.", parameter);
        var copy = new List<string>(columns);
        for (var i = 0; i < copy.Count; i++)
        {
            var column = copy[i];
            if (column is null) throw new ArgumentNullException(parameter, $"{member}: column {i + 1} is null.");
            if (column.Length == 0 || string.IsNullOrWhiteSpace(column))
                throw new ArgumentException($"{member}: column {i + 1} is empty or blank.", parameter);
            if (DdlLiterals.TextDefect(column) is { } defect)
                throw new ArgumentException($"{member}: column {i + 1} holds {defect}.", parameter);
            var first = copy.FindIndex(earlier => string.Equals(earlier, column, StringComparison.Ordinal));
            if (first < i) throw new ArgumentException($"{member}: column '{column}' is named at positions {first + 1} and {i + 1}.", parameter);
        }
        return copy;
    }

    // How a constraint kind is said in a refusal, so that both providers word it the same way.
    internal static string Word(CatalogConstraintKind kind) => kind switch
    {
        CatalogConstraintKind.PrimaryKey => "primary key",
        CatalogConstraintKind.ForeignKey => "foreign key",
        CatalogConstraintKind.Unique => "unique",
        CatalogConstraintKind.Check => "check",
        _ => kind.ToString(),
    };
}
