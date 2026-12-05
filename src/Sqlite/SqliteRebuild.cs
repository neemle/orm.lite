using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

public interface ISqliteTriggerRegenerator
{
    bool Owns(string triggerName);

    /// <summary>
    /// Whether a trigger that <see cref="Owns(string)"/> by name belongs to the history of <paramref name="table"/>,
    /// given the specification marker stored for it (null when there is none). The default keeps the name decision.
    /// </summary>
    bool Owns(string table, string triggerName, string? marker) => Owns(triggerName);

    IReadOnlyList<Node> Recreate(string table, IReadOnlyList<string> columns, IReadOnlyList<string> triggers, string? marker);
}

internal sealed record RebuildEntry(DefinitionKind Kind, string? Name, Node Node, TableDefinition? Original)
{
    internal bool IsForeignKey => Node is ForeignKeyDef || Original is { } original && SqliteSqlText.IsForeignKey(original);
}

// ORML-421: everything a rebuild keeps as stored, handed to a planner before it plans a statement: the edit (the table's
// own definitions), every object of the database, the objects the rebuild takes apart and puts back, and the names of the
// history triggers the library writes again itself.
internal sealed record RebuildScope(
    RebuildEdit Edit, IReadOnlyList<SchemaObject> Objects, SqliteRebuildObjects Found, IReadOnlyCollection<string> Owned);

internal sealed class RebuildEdit
{
    private readonly string _table;

    private readonly List<RebuildEntry> _entries;

    internal RebuildEdit(string table, ParsedTable parsed)
    {
        _table = table;
        _entries = parsed.Definitions.Select(d => new RebuildEntry(d.Kind, d.Name, new SqliteStored(d.Text), d)).ToList();
        Originals = parsed.Definitions;
        Tail = parsed.Tail;
    }

    internal string Tail { get; }

    // The definitions of the stored table as they were written, before any edit.
    internal IReadOnlyList<TableDefinition> Originals { get; }

    // False while no edit changed the stored table text; a rebuild of an unchanged table has nothing to do.
    internal bool Changed { get; private set; }

    internal NodeList Nodes => NodeList.Of(_entries.Select(e => e.Node));

    internal IEnumerable<string> ColumnNames => _entries.Where(e => e.Kind == DefinitionKind.Column).Select(e => e.Name!);

    internal void AddColumn(ColumnDef column)
    {
        var last = _entries.FindLastIndex(e => e.Kind == DefinitionKind.Column);
        _entries.Insert(last + 1, new RebuildEntry(DefinitionKind.Column, column.Column, column, null));
        Changed = true;
    }

    // ORML-286: the one add of a named table-level constraint (a foreign key, a unique constraint): the definition is written after
    // the stored ones, under a name that no constraint of the table carries, of any kind and wherever it is written.
    internal void AddConstraint(Node definition, string name)
    {
        if (_entries.Any(e => e.Kind == DefinitionKind.Constraint && Named(e, name)) || Carriers(name, null).Any())
            throw new InvalidOperationException($"table '{_table}' already has a constraint named '{name}'.");
        _entries.Add(new RebuildEntry(DefinitionKind.Constraint, name, definition, null));
        Changed = true;
    }

    internal RebuildEntry RequireForeignKey(string constraint) =>
        _entries.FirstOrDefault(e => e.Kind == DefinitionKind.Constraint && e.IsForeignKey && Named(e, constraint))
        ?? throw new InvalidOperationException($"table '{_table}' has no foreign key constraint named '{constraint}'.");

    // ORML-277: every named constraint of the stored table that carries the name, wherever it is written (a table-level
    // definition, or a CONSTRAINT <name> clause inline on a column), restricted to one kind when <paramref name="only"/> is set.
    private List<(RebuildEntry Entry, TableDefinition Original, string Name, CatalogConstraintKind Kind)> Carriers(
        string constraint, CatalogConstraintKind? only)
    {
        var found = new List<(RebuildEntry, TableDefinition, string, CatalogConstraintKind)>();
        foreach (var entry in _entries)
        {
            if (entry.Original is not { } original) continue;
            foreach (var (name, kind) in SqliteSqlText.NamedConstraints(original))
                if (SqliteNames.Same(name, constraint) && (only is not { } wanted || kind == wanted))
                    found.Add((entry, original, name, kind));
        }
        return found;
    }

    // ORML-277: drops the constraint of that name from the stored table, wherever it is written: a table-level definition is
    // removed, an inline CONSTRAINT <name> clause of the asked kind is cut out of its column's text (through the one reader of a
    // stored column, which refuses a clause it cannot segment) and the column's other clauses stay, whatever names they carry.
    // With <paramref name="only"/> a constraint of another kind is not the one asked for, and is refused as absent by the
    // kind's name. SQLite does not keep names apart, so a name that two constraints carry is refused by name rather than
    // choosing one. A WITHOUT ROWID table is its primary key, so the table written without one is not valid SQL and that drop is
    // refused by name.
    internal void DropNamed(string constraint, CatalogConstraintKind? only)
    {
        var carriers = Carriers(constraint, only);
        if (carriers.Count == 0)
            throw Absent(constraint, only);
        if (carriers.Count > 1)
            throw new InvalidOperationException(
                $"table '{_table}' has {carriers.Count} constraints named '{constraint}' (SQLite accepts the same name twice), so none is dropped by "
                + "that name; nothing was changed. Give them distinct names first.");
        var (entry, original, name, kind) = carriers[0];
        if (kind == CatalogConstraintKind.PrimaryKey && SqliteSqlText.IsWithoutRowid(Tail))
            throw new NotSupportedException(
                $"constraint '{name}' is the primary key of table '{_table}', which is WITHOUT ROWID; SQLite stores such a table "
                + "as its primary key, so the key cannot be dropped and nothing was changed.");
        if (original.Kind == DefinitionKind.Constraint) Remove(entry);
        else CutInline(original, name, kind);
    }

    // The refusal of a drop that found no carrier of the asked kind: a constraint of another kind that carries the name is said by
    // its kind (ORML-286, so that a rollback never drops a constraint of a kind the migration did not add), and the wording
    // "has no foreign key constraint named" of ORML-277 stays in front for the foreign key.
    private InvalidOperationException Absent(string constraint, CatalogConstraintKind? only)
    {
        if (only is { } wanted && Carriers(constraint, null) is [{ Kind: var held }, ..])
            return new InvalidOperationException(
                $"table '{_table}' has no {ConstraintNames.Word(wanted)} constraint named '{constraint}': the constraint of that name is a {ConstraintNames.Word(held)} one, "
                + $"and this drop is for {ConstraintNames.Word(wanted)} constraints only; use DropConstraint(table, name, ifExists) to drop a constraint of any kind. Nothing was changed.");
        return new InvalidOperationException(only == CatalogConstraintKind.ForeignKey
            ? $"table '{_table}' has no foreign key constraint named '{constraint}'."
            : $"table '{_table}' has no constraint named '{constraint}'.");
    }

    private void CutInline(TableDefinition column, string name, CatalogConstraintKind kind)
    {
        var where = string.Format(System.Globalization.CultureInfo.InvariantCulture, SqliteColumnDataLiterals.Where, column.Name, _table);
        EditColumn(column.Name!, d =>
        {
            var parts = SqliteColumnText.Split(d, where);
            parts.Clauses.RemoveAll(c => SqliteSqlText.Tokenize(c.Text) is [{ } head, { } named, ..]
                && head.IsWord("CONSTRAINT") && SqliteNames.Same(named.Value, name) && KindOf(c.Kind) == kind);
            return parts.Render();
        });
    }

    private static CatalogConstraintKind? KindOf(ColumnClauseKind clause) => clause switch
    {
        ColumnClauseKind.PrimaryKey => CatalogConstraintKind.PrimaryKey,
        ColumnClauseKind.Unique => CatalogConstraintKind.Unique,
        ColumnClauseKind.Check => CatalogConstraintKind.Check,
        ColumnClauseKind.References => CatalogConstraintKind.ForeignKey,
        _ => null,
    };

    internal void Remove(RebuildEntry entry)
    {
        _entries.Remove(entry);
        Changed = true;
    }

    internal void Replace(RebuildEntry entry, Node replacement)
    {
        _entries[_entries.IndexOf(entry)] = entry with { Node = replacement, Original = null };
        Changed = true;
    }

    // ORML-282: the stored definition of one column as it was written.
    internal TableDefinition StoredColumn(string column) =>
        Originals.FirstOrDefault(d => d.Kind == DefinitionKind.Column && d.Name is not null && SqliteNames.Same(d.Name, column))
        ?? throw new InvalidOperationException($"table '{_table}' has no column named '{column}'.");

    // ORML-282: rewrites the stored text of one column; the text it returns equal to the stored one changes nothing.
    internal void EditColumn(string column, Func<TableDefinition, string> edit)
    {
        var entry = _entries.FirstOrDefault(e => e.Kind == DefinitionKind.Column && Named(e, column) && e.Original is not null)
            ?? throw new InvalidOperationException($"table '{_table}' has no column named '{column}'.");
        var text = edit(entry.Original!);
        if (string.Equals(text, entry.Original!.Text, StringComparison.Ordinal)) return;
        _entries[_entries.IndexOf(entry)] = entry with { Node = new SqliteStored(text), Original = null };
        Changed = true;
    }

    private static bool Named(RebuildEntry entry, string name) =>
        entry.Name is not null && SqliteNames.Same(entry.Name, name);
}

internal sealed partial class SqliteMigrationUnit
{
    private async Task<IReadOnlyList<Statement>> RebuildAsync(
        SqliteCatalog catalog, string table, Action<RebuildEdit> change, CancellationToken ct, Action<RebuildScope>? inspect = null)
    {
        RequireEnforcementOff(table);
        var objects = await catalog.ObjectsAsync(ct);
        var current = SqliteCatalog.TableOf(objects, table)
            ?? throw new InvalidOperationException($"table '{table}' does not exist.");
        var temporary = current.Name + SqliteDataLiterals.RebuildSuffix;
        if (SqliteCatalog.TableOf(objects, temporary) is not null)
            throw new InvalidOperationException(
                $"table '{temporary}' already exists, so the rebuild of '{table}' has nowhere to copy to.");

        var edit = new RebuildEdit(table, SqliteSqlText.ParseTable(current.Sql));
        change(edit);
        if (!edit.Changed) return [];
        var remaining = edit.ColumnNames.ToList();
        var copied = await CopiedColumnsAsync(catalog, current.Name, edit.Originals.Where(d => d.Kind == DefinitionKind.Column).Select(d => d.Name!).ToList(), remaining, ct);

        var found = new SqliteRebuildObjects(objects, current.Name);
        var (history, marker) = await OwnedHistoryAsync(catalog, found.Own, current.Name, ct);
        var owned = history.Select(o => o.Name).ToList();
        inspect?.Invoke(new RebuildScope(edit, objects, found, owned));
        var regenerated = owned.Count == 0 ? [] : provider.Triggers.Recreate(current.Name, remaining, owned, marker);

        var plan = new List<Node>(found.Drops());
        plan.Add(new SqliteCreateTableFrom(temporary, edit.Nodes, edit.Tail));
        if (Autoincrement(current.Sql)) plan.Add(KeepSequence(current.Name, temporary));
        plan.Add(new SqliteCopyRows(current.Name, temporary, NodeList.Of(copied)));
        plan.Add(new DropTable(current.Name));
        plan.Add(new SqliteRenameTable(temporary, current.Name));
        plan.AddRange(found.Restores(owned, regenerated));
        return Compile(plan);
    }

    // ORML-120: dropping an AUTOINCREMENT table drops its row in sqlite_sequence, so the copy would start again after its
    // largest surviving key and hand out the key of a row deleted before the rebuild. The copy takes the original's high
    // water mark before any row arrives; the rename then carries that row over to the table's own name.
    private static bool Autoincrement(string sql) =>
        SqliteSqlText.Tokenize(sql).Any(t => t.IsWord(SqliteDataLiterals.Autoincrement));

    private static Node KeepSequence(string table, string copy) => new SqliteStored(string.Format(
        System.Globalization.CultureInfo.InvariantCulture, SqliteDataLiterals.KeepSequence, Text(copy), Text(table)));

    private static string Text(string value) => SqliteDataLiterals.Quote
        + value.Replace(SqliteDataLiterals.Quote, SqliteDataLiterals.DoubledQuote, StringComparison.Ordinal)
        + SqliteDataLiterals.Quote;

    // ORML-390: the copy list is the catalogue's columns that the stored text still defines. When the text read by the tokenizer
    // and the catalogue do not name the same columns, a column would be left out of the copy and its values lost without a
    // word, so the rebuild is refused by name before any statement is planned. Names are compared as SQLite compares them.
    private static async Task<List<Node>> CopiedColumnsAsync(
        SqliteCatalog catalog, string table, IReadOnlyCollection<string> declared, IReadOnlyCollection<string> remaining, CancellationToken ct)
    {
        var stored = await catalog.TableColumnsAsync(table, ct);
        var unread = stored.Where(c => !declared.Any(d => SqliteNames.Same(d, c.Name))).Select(c => c.Name).ToList();
        var absent = declared.Where(d => !stored.Any(c => SqliteNames.Same(d, c.Name))).ToList();
        if (unread.Count + absent.Count > 0)
            throw new InvalidOperationException(
                $"the stored definition of table '{table}' and the catalogue do not name the same columns (columns the catalogue lists that the definition does not name: "
                + $"{Names(unread)}; columns the definition names that the catalogue does not list: {Names(absent)}), so a rebuild would lose the values of a column; "
                + "nothing was changed.");
        return stored
            .Where(c => c.Copyable && remaining.Any(r => Same(r, c.Name)))
            .Select(c => (Node)new ColumnRef(c.Name))
            .ToList();
    }

    private static string Names(IReadOnlyList<string> names) =>
        names.Count == 0 ? "none" : string.Join(", ", names.Select(n => "'" + n + "'"));

    private void RequireEnforcementOff(string table)
    {
        if (_off) return;
        throw new InvalidOperationException(
            $"rebuilding table '{table}' needs foreign key enforcement off outside the transaction, "
            + "and this unit did not switch it off; the rebuild would delete the rows of every child table.");
    }
}
