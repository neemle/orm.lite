using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// ORML-286: the rules of one CREATE TABLE that no single member can see. The duplicate-name rule runs where a CreateTable is made
// by the builder and again where DdlCompiler validates any CreateTable, because SQLite accepts the same constraint name twice
// without a word (CX3: nothing is silently accepted on one provider and refused on the other).
internal static class TableRules
{
    // The named constraints a CreateTable carries: the entity baseline and the foreign-key baseline put definitions in Columns
    // as well as in Constraints, so both lists are read. The primary key is unnamed and is not one of them.
    internal static IEnumerable<string> NamesOf(CreateTable table) =>
        (table.Columns.Concat(table.Constraints ?? NodeList.Empty)).Select(NameOf).OfType<string>();

    private static string? NameOf(Node definition) => definition switch
    {
        TableConstraintDef def => def.Constraint,
        ColumnDef { Check: { } check } => check.Constraint,
        ForeignKeyDef key => key.Constraint,
        _ => null,
    };

    // Constraint names are one namespace per table, compared ASCII case-insensitively (the SQLite rule); the neutral API refuses
    // a pair that SQLite reads as one name.
    internal static void RequireDistinctConstraintNames(CreateTable table, string parameter)
    {
        var seen = new List<string>();
        foreach (var name in NamesOf(table))
        {
            if (seen.Any(earlier => AsciiNames.Same(earlier, name)))
                throw new ArgumentException(
                    $"table '{table.Table}' declares the constraint name '{name}' twice (constraint names are one namespace per table, "
                    + "compared without regard to ASCII case); give each constraint its own name.",
                    parameter);
            seen.Add(name);
        }
    }

    // ORML-286: what the builder can check once the whole table is declared, whatever the order of its calls: the key and unique
    // columns must be declared (compared exactly, as PostgreSQL compares; a case-different name is valid on SQLite only, so the
    // neutral API refuses it), a table-level key's columns must be NOT NULL (PostgreSQL makes them so, SQLite does not: the
    // table states it), and a table has one primary key, written one way. Not applied at DdlCompiler: a hand-built CreateTable
    // and the entity baseline are the author's.
    internal static void RequireValidKeys(string table, TableBuilder builder, string parameter)
    {
        var columns = builder.Columns.OfType<ColumnDef>().ToList();
        var inline = columns.Where(c => c.PrimaryKey).ToList();
        var keys = builder.Constraints.OfType<TablePrimaryKey>().ToList();
        if (keys.Count > 1)
            throw new ArgumentException($"table '{table}': PrimaryKey was called {keys.Count} times; a table has one primary key.", parameter);
        if (keys.Count == 1 && inline.Count > 0)
            throw new ArgumentException(
                $"table '{table}': PrimaryKey is declared and column '{inline[0].Column}' is declared primaryKey: true; a table has one primary key, "
                + "so state it one way.", parameter);
        if (inline.Count > 1)
            throw new ArgumentException(
                $"table '{table}': columns '{inline[0].Column}' and '{inline[1].Column}' are both declared primaryKey: true; a table has one primary key, "
                + "so declare it with PrimaryKey over both columns.", parameter);
        foreach (var definition in builder.Constraints)
            foreach (var column in KeyColumns(definition))
            {
                var declared = columns.FirstOrDefault(c => string.Equals(c.Column, column, StringComparison.Ordinal))
                    ?? throw new ArgumentException(
                        $"table '{table}': {Describe(definition)} names column '{column}', which the table does not declare (names are compared exactly).", parameter);
                if (definition is TablePrimaryKey && declared.Nullable)
                    throw new ArgumentException(
                        $"table '{table}': PrimaryKey names column '{column}', which is declared nullable; declare it with nullable: false.", parameter);
            }
    }

    // ORML-281: every column a check of the table names must be declared by the builder, matched exactly (a case-different name is
    // valid on SQLite only). Not applied at DdlCompiler: a hand-built CreateTable is the author's.
    internal static void RequireCheckColumns(string table, TableBuilder builder, string parameter)
    {
        var declared = builder.Columns.OfType<ColumnDef>().Select(c => c.Column).ToList();
        var checks = builder.Columns.OfType<ColumnDef>().Select(c => c.Check).Concat(builder.Constraints.OfType<CheckDef>()).OfType<CheckDef>();
        foreach (var check in checks)
            foreach (var column in CheckRules.ColumnsOf(check.Predicate))
                if (!declared.Contains(column, StringComparer.Ordinal))
                    throw new ArgumentException(
                        $"table '{table}': the check '{check.Constraint}' names column '{column}', which the table does not declare (names are compared exactly).", parameter);
    }

    private static IEnumerable<string> KeyColumns(Node definition) => definition switch
    {
        TablePrimaryKey key => key.Columns.OfType<ColumnRef>().Select(c => c.Column),
        UniqueDef unique => unique.Columns.OfType<ColumnRef>().Select(c => c.Column),
        _ => [],
    };

    private static string Describe(Node definition) => definition is UniqueDef unique ? $"the unique constraint '{unique.Constraint}'" : "PrimaryKey";
}
