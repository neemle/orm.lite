using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

// ORML-282: the unit of one PostgreSQL migration. It compiles every operation as the generic statement planner does,
// and before the first statement of a column change that states its current type it reads the live column, so a change
// planned against a column that is not what the migration says fails the unit by name before anything is written.
// MigrationRunner plans each operation after the previous one ran, so a column added earlier in the same unit is seen.
// ORML-277: a foreign key added with IfNotExists is decided the same way: the constraint is read from the catalogue inside
// the unit's transaction when the operation is planned, and a key of that name already on the table plans nothing.
internal sealed class PostgresMigrationUnit(ISqlProvider provider, DbConnection connection) : IMigrationUnit
{
    // The statement of a guarded add is the plain add: the guard is the catalogue read, not a statement.
    internal static Node Unguarded(Node operation) =>
        operation is AddForeignKey { IfNotExists: true } add ? add with { IfNotExists = false } : operation;

    public async Task<IReadOnlyList<Statement>> PlanAsync(Node operation, DbTransaction transaction, CancellationToken ct)
    {
        if (operation is AlterColumn { From: not null } alter) await GuardAsync(alter, transaction, ct);
        if (operation is AddForeignKey { IfNotExists: true } add
            && await new PostgresCatalog(provider, connection, transaction).ConstraintAsync(add.Table, add.Constraint, ct) is not null)
            return [];
        if (operation is DropForeignKey drop) await RequireForeignKeyAsync(drop, transaction, ct);
        return DdlCompiler.Compile(Unguarded(operation), provider);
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
