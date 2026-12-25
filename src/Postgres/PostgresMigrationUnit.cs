using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

// ORML-282: the unit of one PostgreSQL migration. It compiles every operation as the generic statement planner does,
// and before the first statement of a column change that states its current type it reads the live column, so a change
// planned against a column that is not what the migration says fails the unit by name before anything is written.
// MigrationRunner plans each operation after the previous one ran, so a column added earlier in the same unit is seen.
// ORML-277: a foreign key added with IfNotExists is decided the same way (ORML-286: so is any constraint added with AddConstraint): the constraint is read from the catalogue inside
// the unit's transaction when the operation is planned, and a key of that name already on the table plans nothing.
internal sealed class PostgresMigrationUnit(ISqlProvider provider, DbConnection connection, string? version)
    : IMigrationUnit
{
    // The constraint a guarded add decides on, by table and name: a foreign key (ORML-277) or any other named constraint added with
    // AddConstraint (ORML-286); null for every other operation.
    internal static (string Table, string Name)? Guarded(Node operation) => operation switch
    {
        AddForeignKey { IfNotExists: true } add => (add.Table, add.Constraint),
        AddConstraint { IfNotExists: true } add => (add.Table, add.Definition.Constraint),
        _ => null,
    };

    // The statement of a guarded add is the plain add: the guard is the catalogue read, not a statement.
    internal static Node Unguarded(Node operation) => operation switch
    {
        AddForeignKey { IfNotExists: true } add => add with { IfNotExists = false },
        AddConstraint { IfNotExists: true } add => add with { IfNotExists = false },
        _ => operation,
    };

    // The port contract: PlanAsync validates the operation before it reads the catalogue (the guards below read it
    // with the names of the operation) and before the early returns of the sequence ownership. The runner validates
    // first; a direct caller is held to the same rules. What only the writer refuses is refused as before, at Compile
    // or by the name check of a catalogue read.
    public async Task<IReadOnlyList<Statement>> PlanAsync(Node operation, DbTransaction transaction, CancellationToken ct)
    {
        PostgresScriptRules.Refuse(operation);
        DdlCompiler.Validate(operation, provider);
        // ORML-388: a guarded CreateSequence and its owned drop are blocks that decide against the catalogue
        // themselves.
        if (PostgresSequenceOwnership.Plan(operation, version) is { } sequence)
            return DdlCompiler.Compile(sequence, provider);
        if (operation is AlterColumn { From: not null } alter) await GuardAsync(alter, transaction, ct);
        if (Guarded(operation) is { } guarded
            && await new PostgresCatalog(provider, connection, transaction).ConstraintAsync(guarded.Table, guarded.Name, ct) is not null)
            return [];
        await RequireForeignKeysAsync(operation, transaction, ct);
        if (operation is DropConstraint { OnlyKind: { } kind } only) await RequireKindAsync(only, kind, transaction, ct);
        return DdlCompiler.Compile(Unguarded(operation), provider);
    }

    private async Task RequireForeignKeysAsync(Node operation, DbTransaction transaction, CancellationToken ct)
    {
        if (operation is DropForeignKey drop) await RequireForeignKeyAsync(drop, transaction, ct);
        else if (operation is Script script)
            foreach (var member in script.Statements) await RequireForeignKeysAsync(member, transaction, ct);
    }

    // ORML-277: PostgreSQL drops whatever constraint carries the name, so DropForeignKey reads the catalogue first and refuses a
    // constraint of another kind by name (DropConstraint is the member that drops any kind), as SQLite does. An absent
    // constraint is left to the statement: the server's error without IfExists, no statement effect with it.
    private async Task RequireForeignKeyAsync(DropForeignKey node, DbTransaction transaction, CancellationToken ct)
    {
        var found = await new PostgresCatalog(provider, connection, transaction).ConstraintAsync(node.Table, node.Constraint, ct);
        if (found is { Kind: not CatalogConstraintKind.ForeignKey })
            throw new InvalidOperationException(
                $"table '{node.Table}' has no foreign key constraint named '{node.Constraint}': the constraint of that name is a "
                + $"{found.Kind} one, and DropForeignKey drops foreign keys only; "
                + (found.Kind == CatalogConstraintKind.NotNull
                    ? "change a column's nullability with AlterColumn. Nothing was changed."
                    : "use DropConstraint to drop a constraint of any kind. Nothing was changed."));
    }

    // ORML-286: the same kind check for a DropConstraint that is for one kind (the derived inverse of a unique constraint's add).
    private async Task RequireKindAsync(DropConstraint node, CatalogConstraintKind kind, DbTransaction transaction, CancellationToken ct)
    {
        var found = await new PostgresCatalog(provider, connection, transaction).ConstraintAsync(node.Table, node.Constraint, ct);
        if (found is not null && found.Kind != kind)
            throw new InvalidOperationException(
                $"table '{node.Table}' has no {ConstraintNames.Word(kind)} constraint named '{node.Constraint}': the constraint of that name is a "
                + $"{ConstraintNames.Word(found.Kind)} one, and this drop is for {ConstraintNames.Word(kind)} constraints only; "
                + (found.Kind == CatalogConstraintKind.NotNull
                    ? "change a column's nullability with AlterColumn. Nothing was changed."
                    : "use DropConstraint(table, name, ifExists) to drop a constraint of any kind. Nothing was changed."));
    }

    public Task VerifyAsync(DbTransaction transaction, CancellationToken ct) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task GuardAsync(AlterColumn node, DbTransaction transaction, CancellationToken ct)
    {
        var columns = await new PostgresCatalog(provider, connection, transaction).ColumnsAsync(node.Table, ct);
        var live = columns.FirstOrDefault(c => string.Equals(c.Name, node.Column, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"column '{node.Column}' of table '{node.Table}' does not exist, so it cannot be changed; nothing was changed.");
        var stated = Spelling(node.From!);
        if (!string.Equals(live.NativeType, stated, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"column '{node.Column}' of table '{node.Table}' is {live.NativeType}, not the {stated} the migration states; nothing was changed.");
    }

    // The catalogue spells a type without a space after the comma of a precision and a scale.
    private string Spelling(TypeRef type) => provider.CreateSerializer().Fragment(type).Replace(PostgresAlterColumnDataLiterals.SpacedSeparator, PostgresAlterColumnDataLiterals.CatalogueSeparator, StringComparison.Ordinal);
}
