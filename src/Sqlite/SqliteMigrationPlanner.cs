using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

internal sealed class SqliteMigrationPlanner(SqliteProvider provider) : IMigrationPlanner
{
    public void Validate(IReadOnlyList<Node> operations)
    {
        foreach (var operation in operations) ValidateOperation(operation, provider);
    }

    // The whole refusal of one operation. The migration unit calls it too, at the entry of PlanAsync: that member is
    // public (IMigrationUnit), so a caller that does not go through the runner reaches it with the operation unchecked,
    // and the unit plans most operations from the catalogue and writes the text itself.
    internal static void ValidateOperation(Node operation, SqliteProvider provider)
    {
        ArgumentNullException.ThrowIfNull(operation);
        Check(operation);
        DdlCompiler.Validate(operation, provider);
        if (operation is Script script) SqliteScriptRules.Refuse(script);
        if (operation is HistoryTableNode)
            throw new CapabilityNotSupportedException(provider.Id, operation.Name, Capability.RowHistoryTriggers);
    }

    private static void Check(Node node)
    {
        if (node is TypeRef { Kind: ColumnType.Decimal } decimalType && !SqliteDecimal.Accepts(decimalType))
            throw SqliteDecimal.Refusal(decimalType);
        if (node is OrderTerm { Collation: { } collation } && !SqliteDataLiterals.Collations.Split(SqliteDataLiterals.CollationSeparator).Contains(collation, StringComparer.OrdinalIgnoreCase))
            throw new NotSupportedException(string.Format(System.Globalization.CultureInfo.InvariantCulture, SqliteDataLiterals.CollationMessage, collation, SqliteDataLiterals.Collations));
        if (node is UpdateData update) RefuseFoldedDuplicates(update);
        if (node is InsertSelect insert) RefuseFoldedDuplicates(insert);
        if (node is UniqueDef unique) RefuseFoldedKey(unique.Constraint, unique.Columns);
        if (node is TablePrimaryKey key) RefuseFoldedKey(null, key.Columns);
        foreach (var child in node.Children()) Check(child);
    }

    // ORML-284: SQLite reads two names that differ only in the case of ASCII letters as one column, so an UpdateData that
    // assigns a and A would assign one column twice and SQLite would accept it. Exact repeats are refused at the builder;
    // this is the case-folded one, and a node built by hand.
    private static void RefuseFoldedDuplicates(UpdateData update)
    {
        if (update.Assignments.Any(a => a is not Assignment))
            throw new NotSupportedException(
                $"UpdateData on table '{update.Table}' holds a slot of its SET list that is not an Assignment; build the list with ColumnAssignment.Set. Nothing was executed.");
        var columns = update.Assignments.OfType<Assignment>().Select(a => a.Target.Column).ToList();
        for (var i = 0; i < columns.Count; i++)
            for (var j = i + 1; j < columns.Count; j++)
                if (SqliteNames.Same(columns[i], columns[j]))
                    throw new NotSupportedException(
                        $"UpdateData on table '{update.Table}' assigns the columns '{columns[i]}' and '{columns[j]}', which SQLite reads as one column; "
                        + "assign it once. Nothing was executed.");
    }

    // ORML-286: the same reading for the columns of a unique constraint or a table-level primary key (the builder refuses exact repeats;
    // this is the case-folded one, and a node built by hand).
    private static void RefuseFoldedKey(string? constraint, NodeList columns)
    {
        var names = columns.OfType<ColumnRef>().Select(c => c.Column).ToList();
        for (var i = 0; i < names.Count; i++)
            for (var j = i + 1; j < names.Count; j++)
                if (SqliteNames.Same(names[i], names[j]))
                    throw new NotSupportedException(
                        $"{(constraint is null ? "the PRIMARY KEY" : "the UNIQUE constraint '" + constraint + "'")} names the columns '{names[i]}' and '{names[j]}', "
                        + "which SQLite reads as one column; name it once. Nothing was executed.");
    }

    // ORML-285: the same reading for the target columns of an InsertSelect and for its conflict key; exact repeats are refused
    // at the builder, this is the case-folded one, and a node built by hand.
    private static void RefuseFoldedDuplicates(InsertSelect insert)
    {
        RefuseFolded(insert, false, insert.Columns.OfType<ColumnRef>().Select(c => c.Column).ToList());
        if (insert.Conflict is { } conflict)
            RefuseFolded(insert, true, conflict.Target.OfType<ColumnRef>().Select(c => c.Column).ToList());
    }

    private static void RefuseFolded(InsertSelect insert, bool key, List<string> columns)
    {
        for (var i = 0; i < columns.Count; i++)
            for (var j = i + 1; j < columns.Count; j++)
                if (SqliteNames.Same(columns[i], columns[j]))
                    throw new NotSupportedException(
                        $"InsertSelect on table '{insert.Table}' {(key ? "names the conflict key columns" : "inserts into the columns")} '{columns[i]}' and '{columns[j]}', "
                        + "which SQLite reads as one column; name it once. Nothing was executed.");
    }

    public async ValueTask<IMigrationUnit> BeginUnitAsync(DbConnection connection, IReadOnlyList<Node> operations, CancellationToken ct)
    {
        var unit = new SqliteMigrationUnit(provider, connection, operations.Any(SqliteDispositions.MayRebuild));
        await unit.PrepareAsync(ct);
        return unit;
    }
}

internal sealed partial class SqliteMigrationUnit(SqliteProvider provider, DbConnection connection, bool foreignKeysOff) : IMigrationUnit
{
    private bool _off;

    internal async Task PrepareAsync(CancellationToken ct)
    {
        if (!foreignKeysOff) return;
        await RunPragmaAsync(new SqlitePragma("foreign_keys", null, "OFF"), ct);
        _off = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_off) return;
        _off = false;
        try
        {
            await RunPragmaAsync(new SqlitePragma("foreign_keys", null, "ON"), CancellationToken.None);
        }
        catch (DbException)
        {
        }
    }

    public async Task VerifyAsync(DbTransaction transaction, CancellationToken ct)
    {
        if (!_off) return;
        var rows = await new SqliteCatalog(provider, connection, transaction).RowsAsync(new SqlitePragma("foreign_key_check"), ct);
        if (rows.Count == 0) return;
        var first = rows[0];
        throw new InvalidOperationException(
            $"the migration leaves {rows.Count} row(s) that violate a foreign key, the first in table '{first[0]}' (row {first[1]}) against '{first[2]}'; nothing was changed.");
    }

    private async Task RunPragmaAsync(Node pragma, CancellationToken ct)
    {
        var statement = StatementCompiler.Compile(pragma, provider, StatementKind.Ddl);
        await using var command = connection.CreateCommand();
        command.CommandText = statement.Text;
        await command.ExecuteNonQueryAsync(ct);
    }

    private Statement Compile(Node node) => StatementCompiler.Compile(node, provider, StatementKind.Ddl);

    private List<Statement> Compile(IEnumerable<Node> nodes) => nodes.Select(Compile).ToList();

    // The port contract: PlanAsync refuses what the planner's Validate refuses, before it reads the catalogue. The
    // runner validates first, so this costs it a second walk of each operation and nothing else; a direct caller is
    // held to the same rules.
    public async Task<IReadOnlyList<Statement>> PlanAsync(Node operation, DbTransaction transaction, CancellationToken ct)
    {
        SqliteMigrationPlanner.ValidateOperation(operation, provider);
        return await PlanValidatedAsync(operation, transaction, ct);
    }

    private async Task<IReadOnlyList<Statement>> PlanValidatedAsync(
        Node operation, DbTransaction transaction, CancellationToken ct)
    {
        var catalog = new SqliteCatalog(provider, connection, transaction);
        return operation switch
        {
            AddColumn n => await AddColumnAsync(catalog, n, ct),
            DropColumn n => await DropColumnAsync(catalog, n, ct),
            AlterColumn n => await AlterColumnAsync(catalog, n, ct),
            DropTable n => await DropTableAsync(catalog, n, ct),
            DropIndex n => await DropIndexAsync(catalog, n, ct),
            CreateIndex n => await CreateIndexAsync(catalog, n, ct),
            CreateView n => PlanCreateView(n),
            DropView n => await DropViewAsync(catalog, n, ct),
            DropTrigger n => await DropTriggerAsync(catalog, n, ct),
            AddForeignKey n => await AddForeignKeyAsync(catalog, n, ct),
            AddConstraint n => await AddConstraintAsync(catalog, n, ct),
            DropForeignKey n => await DropForeignKeyAsync(catalog, n, ct),
            DropConstraint n => await DropConstraintAsync(catalog, n, ct),
            ConvertForeignKeyAction n => await ConvertForeignKeyAsync(catalog, n, ct),
            SoftDeleteColumn n => await SoftDeleteColumnAsync(catalog, n, ct),
            ConvertToLiveOnlyIndex n => await LiveOnlyIndexAsync(catalog, n, ct),
            ReconcileIndexes n => await ReconcileAsync(catalog, n, ct),
            ReconcileIndex n => await ReconcileAsync(catalog, n, ct),
            RowHistoryInstall n => await HistoryInstallAsync(catalog, n, ct),
            RowHistoryFunction => [],
            RenameColumn n => await RenameColumnAsync(catalog, n, ct),
            RenameTable n => await RenameTableAsync(catalog, n, ct),
            Script n => await ScriptAsync(n, transaction, ct),
            _ => [Compile(operation)],
        };
    }

    private async Task<IReadOnlyList<Statement>> ScriptAsync(Script script, DbTransaction transaction, CancellationToken ct)
    {
        SqliteScriptRules.Refuse(script);
        var planned = new List<Statement>();
        foreach (var statement in script.Statements)
            planned.AddRange(await PlanValidatedAsync(statement, transaction, ct));
        return planned;
    }

    private static bool Same(string left, string right) => SqliteNames.Same(left, right);

    private async Task<IReadOnlyList<Statement>> AddColumnAsync(SqliteCatalog catalog, AddColumn node, CancellationToken ct)
    {
        var exists = (await catalog.TableColumnsAsync(node.Table, ct)).Any(c => Same(c.Name, node.Column.Column));
        if (node.IfNotExists && exists) return [];
        if (SqliteDispositions.NativeAddable(node.Column))
            return await WithHistoryAsync(catalog, node.Table, [Compile(node with { IfNotExists = false })], columns => [.. columns, node.Column.Column], null, ct);
        return await RebuildAsync(catalog, node.Table, edit => edit.AddColumn(node.Column), ct);
    }

    private async Task<IReadOnlyList<Statement>> DropColumnAsync(SqliteCatalog catalog, DropColumn node, CancellationToken ct)
    {
        var columns = await catalog.TableColumnsAsync(node.Table, ct);
        var column = columns.FirstOrDefault(c => Same(c.Name, node.Column));
        if (column is null) return node.IfExists ? [] : [Compile(node with { IfExists = false })];
        await RefuseConstraintBoundAsync(catalog, node, column, ct);
        var objects = await catalog.ObjectsAsync(ct);
        var plan = new List<Node>();
        foreach (var index in await catalog.IndexesAsync(node.Table, ct))
        {
            var sql = objects.First(o => o.Type == SqliteDataLiterals.IndexType && Same(o.Name, index.Name)).Sql;
            if (SqliteSqlText.MentionsInKeysOrPredicate(sql, node.Column)) plan.Add(new DropIndex(index.Name, false));
        }
        plan.Add(node with { IfExists = false });
        var statements = Compile(plan);
        statements.AddRange(await MarkerRemovalAsync(catalog, MarkerKey(SqliteDataLiterals.ColumnKind, node.Table + "." + node.Column), ct));
        return await WithHistoryAsync(
            catalog,
            node.Table,
            statements,
            columns => columns.Where(c => !Same(c, node.Column)).ToList(),
            spec => spec with { Unversioned = spec.Unversioned.Where(c => !Same(c, node.Column)).ToList() },
            ct);
    }

    private async Task RefuseConstraintBoundAsync(SqliteCatalog catalog, DropColumn node, TableColumn column, CancellationToken ct)
    {
        if (column.KeyPosition > 0)
            throw Bound(node, SqliteDataLiterals.BoundPrimaryKey);
        foreach (var index in await catalog.RowsAsync(new SqlitePragma("index_list", node.Table), ct))
        {
            if ((string)index[3]! == SqliteDataLiterals.ExplicitIndexOrigin) continue;
            var members = await catalog.RowsAsync(new SqlitePragma("index_info", (string)index[1]!), ct);
            if (members.Any(m => Same((string?)m[2] ?? "", node.Column)))
                throw Bound(node, SqliteDataLiterals.BoundUnique);
        }
        foreach (var table in (await catalog.ObjectsAsync(ct)).Where(o => o.Type == SqliteDataLiterals.TableType))
            foreach (var key in await catalog.RowsAsync(new SqlitePragma("foreign_key_list", table.Name), ct))
            {
                var own = Same(table.Name, node.Table) && Same((string)key[3]!, node.Column);
                var referenced = Same((string)key[2]!, node.Table) && key[4] is string target && Same(target, node.Column);
                if (own || referenced) throw Bound(node, SqliteDataLiterals.BoundForeignKey);
            }
    }

    private static NotSupportedException Bound(DropColumn node, string reason) =>
        new NotSupportedException($"column '{node.Column}' of table '{node.Table}' {reason}; SQLite cannot drop it implicitly as PostgreSQL does, so drop that constraint first.");

    private async Task<IReadOnlyList<Statement>> DropTableAsync(SqliteCatalog catalog, DropTable node, CancellationToken ct)
    {
        var statements = Compile([node]);
        statements.AddRange(await MarkerRemovalAsync(catalog, MarkerKey(SqliteDataLiterals.ColumnKind, node.Table + "." + SoftDeleteColumnDdl.Column), ct));
        statements.AddRange(await MarkerRemovalAsync(catalog, HistoryKey(node.Table), ct));
        return statements;
    }

    private async Task<IReadOnlyList<Statement>> DropIndexAsync(SqliteCatalog catalog, DropIndex node, CancellationToken ct)
    {
        var statements = Compile([node]);
        statements.AddRange(await MarkerRemovalAsync(catalog, MarkerKey(SqliteDataLiterals.IndexKind, node.Index), ct));
        return statements;
    }

    private IReadOnlyList<Statement> PlanCreateView(CreateView node)
    {
        var plan = new List<Node>();
        if (node.Replace) plan.Add(new DropView(node.View));
        plan.Add(new SqliteStored(provider.CreateSerializer().Serialize(node with { Replace = false }).Text));
        plan.AddRange(RememberMarker(MarkerKey(SqliteDataLiterals.ViewKind, node.View), ViewDefinitions.Marker(provider, node)));
        return Compile(plan);
    }

    private async Task<IReadOnlyList<Statement>> DropViewAsync(SqliteCatalog catalog, DropView node, CancellationToken ct)
    {
        var statements = Compile([node]);
        statements.AddRange(await MarkerRemovalAsync(catalog, MarkerKey(SqliteDataLiterals.ViewKind, node.View), ct));
        return statements;
    }

    private static ForeignKeyDef DefinitionOf(AddForeignKey node) =>
        new(node.Constraint, node.Columns, node.ReferencedTable, node.ReferencedColumns, node.OnDelete, node.OnUpdate);

    private Task<IReadOnlyList<Statement>> AddForeignKeyAsync(SqliteCatalog catalog, AddForeignKey node, CancellationToken ct) =>
        GuardedAddAsync(catalog, node.Table, node.Constraint, node.IfNotExists, DefinitionOf(node), ct);

    private Task<IReadOnlyList<Statement>> AddConstraintAsync(SqliteCatalog catalog, AddConstraint node, CancellationToken ct) =>
        GuardedAddAsync(catalog, node.Table, node.Definition.Constraint, node.IfNotExists, node.Definition, ct);

    // ORML-277, ORML-286: a guarded add whose name the table already holds plans nothing, and nothing is rebuilt; the plain add
    // is the rebuild, which refuses a name any constraint of the table carries.
    private async Task<IReadOnlyList<Statement>> GuardedAddAsync(
        SqliteCatalog catalog, string table, string name, bool ifNotExists, Node definition, CancellationToken ct)
    {
        if (ifNotExists && await catalog.ConstraintAsync(table, name, ct) is not null) return [];
        return await RebuildAsync(catalog, table, edit => edit.AddConstraint(definition, name), ct);
    }

    // ORML-277: with IfExists a table that exists and holds no constraint of the name plans nothing; an absent table is the
    // rebuild's own error, and DropForeignKey refuses a constraint of another kind by name, with the flag or without it.
    private static async Task<bool> NothingToDropAsync(SqliteCatalog catalog, string table, string constraint, bool ifExists, CancellationToken ct) =>
        ifExists && await catalog.TableExistsAsync(table, ct) && await catalog.ConstraintAsync(table, constraint, ct) is null;

    private async Task<IReadOnlyList<Statement>> DropForeignKeyAsync(SqliteCatalog catalog, DropForeignKey node, CancellationToken ct)
    {
        if (await NothingToDropAsync(catalog, node.Table, node.Constraint, node.IfExists, ct)) return [];
        return await RebuildAsync(catalog, node.Table, edit => edit.DropNamed(node.Constraint, CatalogConstraintKind.ForeignKey), ct);
    }

    private async Task<IReadOnlyList<Statement>> DropConstraintAsync(SqliteCatalog catalog, DropConstraint node, CancellationToken ct)
    {
        if (await NothingToDropAsync(catalog, node.Table, node.Constraint, node.IfExists, ct)) return [];
        return await RebuildAsync(catalog, node.Table, edit => edit.DropNamed(node.Constraint, node.OnlyKind), ct);
    }

    private async Task<IReadOnlyList<Statement>> ConvertForeignKeyAsync(SqliteCatalog catalog, ConvertForeignKeyAction node, CancellationToken ct)
    {
        var tableObject = SqliteCatalog.TableOf(await catalog.ObjectsAsync(ct), node.Table);
        if (tableObject is null) return [];
        var parsed = SqliteSqlText.ParseTable(tableObject.Sql);
        var definition = parsed.Definitions
            .FirstOrDefault(d => SqliteSqlText.IsForeignKey(d) && d.Name is not null && Same(d.Name, node.Constraint));
        if (definition is null)
        {
            RefuseInline(node, parsed);
            return [];
        }
        var current = ParseKey(node, definition);
        if (current.OnDelete == node.Target) return [];
        RefuseUnplain(node, definition);
        // A conversion changes the delete action only: the key keeps the update action it has.
        var replacement = new ForeignKeyDef(node.Constraint, node.Columns, node.ReferencedTable, node.ReferencedColumns, node.Target, current.OnUpdate);
        return await RebuildAsync(catalog, node.Table, edit => edit.Replace(edit.RequireForeignKey(node.Constraint), replacement), ct);
    }

    // A key declared inline on a column (CONSTRAINT name REFERENCES ...) is one the table rebuild cannot replace, and
    // the conversion must not report it applied: it is refused by name, while planning, before any statement, unless
    // its delete action is already the target (then nothing is to be done, as for a table-level key).
    private static void RefuseInline(ConvertForeignKeyAction node, ParsedTable table)
    {
        foreach (var column in table.Definitions.Where(d => d.Kind == DefinitionKind.Column))
        {
            var tokens = column.Tokens;
            for (var i = 1; i + 2 < tokens.Count; i++)
            {
                if (!tokens[i].IsWord("CONSTRAINT") || !tokens[i + 2].IsWord("REFERENCES")
                    || !tokens[i + 1].Names(node.Constraint)) continue;
                if (InlineDeleteAction(tokens, i + 3) == node.Target) return;
                throw new NotSupportedException(
                    $"ConvertForeignKeyAction on table '{node.Table}', key '{node.Constraint}': the key is declared "
                    + "inline on a column, which the rewritten key cannot replace. Nothing was executed; rewrite "
                    + "the key with a migration of your own (MigrationBuilder.Raw).");
            }
        }
    }

    // The ON DELETE action written after an inline REFERENCES word, up to the next CONSTRAINT clause: NO ACTION when
    // none is written, null when it is one the library does not model (SET DEFAULT).
    private static ReferentialAction? InlineDeleteAction(IReadOnlyList<SqlToken> tokens, int from)
    {
        for (var i = from; i + 2 < tokens.Count && !tokens[i].IsWord("CONSTRAINT"); i++)
        {
            if (!tokens[i].IsWord("ON") || !tokens[i + 1].IsWord("DELETE")) continue;
            try
            {
                return SqliteSqlText.Action(tokens, i + 2);
            }
            catch (NotSupportedException)
            {
                return null;
            }
        }
        return ReferentialAction.NoAction;
    }

    // ORML-426: a key with ON UPDATE (or ON DELETE) SET DEFAULT is one the library cannot write, so the conversion
    // is refused naming the table and the key, while planning, before any statement.
    private static ForeignKeyText ParseKey(ConvertForeignKeyAction node, TableDefinition definition)
    {
        try
        {
            return SqliteSqlText.ParseForeignKey(definition);
        }
        catch (NotSupportedException refusal)
        {
            throw new NotSupportedException(
                $"ConvertForeignKeyAction on table '{node.Table}', key '{node.Constraint}': {refusal.Message} "
                + "Nothing was executed.",
                refusal);
        }
    }

    // ORML-433: the replacement is written from the columns and the actions, so a key that says MATCH or DEFERRABLE
    // would lose it silently. The test is the one definition of a plain key that the schema observation reads too.
    private static void RefuseUnplain(ConvertForeignKeyAction node, TableDefinition definition)
    {
        var references = SqliteSqlText.IndexOfReferences(definition.Tokens, 0);
        if (SqliteSqlText.NotPlainProperty(definition.Tokens, references) is { } property)
            throw new NotSupportedException(
                $"ConvertForeignKeyAction on table '{node.Table}', key '{node.Constraint}': the key says {property}, "
                + "which the rewritten key cannot state, so the conversion would drop it. Nothing was executed; "
                + "rewrite the key with a migration of your own (MigrationBuilder.Raw).");
    }
}
