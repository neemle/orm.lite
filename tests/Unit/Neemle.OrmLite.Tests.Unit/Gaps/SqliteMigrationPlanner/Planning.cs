using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

// Plans one operation the way the runner does: a unit begun for it, the plan inside a transaction, the unit disposed.
internal static class Planning
{
    internal static IVersionedMigrationPlanner Planner => (IVersionedMigrationPlanner)SqliteProvider.Instance.Planner!;

    internal static async Task<IReadOnlyList<string>> PlanAsync(
        ScriptedSqlite database, Node operation, string? version = null)
    {
        var plan = await RunAsync(database, operation, version);
        database.Done();
        return plan;
    }

    internal static async Task<T> RefusedAsync<T>(ScriptedSqlite database, Node operation, string? version = null)
        where T : Exception
    {
        var refusal = await Assert.ThrowsAsync<T>(() => RunAsync(database, operation, version));
        database.Done();
        return refusal;
    }

    private static async Task<IReadOnlyList<string>> RunAsync(ScriptedSqlite database, Node operation, string? version)
    {
        using var caller = new CancellationTokenSource();
        database.Token = caller.Token;
        await using var unit = await Planner.BeginUnitAsync(database, [operation], version, caller.Token);
        // Disposed before the unit, which restores enforcement outside any transaction.
        await using var transaction = await database.BeginTransactionAsync(CancellationToken.None);
        var planned = await unit.PlanAsync(operation, transaction, caller.Token);
        return planned.Select(s => s.Text).ToList();
    }
}
