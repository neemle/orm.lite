using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

// ORML-282: the unit of one PostgreSQL migration. It compiles every operation as the generic statement planner does,
// and before the first statement of a column change that states its current type it reads the live column, so a change
// planned against a column that is not what the migration says fails the unit by name before anything is written.
// MigrationRunner plans each operation after the previous one ran, so a column added earlier in the same unit is seen.
internal sealed class PostgresMigrationUnit(ISqlProvider provider, DbConnection connection) : IMigrationUnit
{
    public async Task<IReadOnlyList<Statement>> PlanAsync(Node operation, DbTransaction transaction, CancellationToken ct)
    {
        if (operation is Script script && script.Statements.OfType<AlterColumn>().Any())
        {
            var planned = new List<Statement>();
            foreach (var member in script.Statements) planned.AddRange(await PlanAsync(member, transaction, ct));
            return planned;
        }
        if (operation is AlterColumn { From: not null } alter) await GuardAsync(alter, transaction, ct);
        return DdlCompiler.Compile(operation, provider);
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
