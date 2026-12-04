using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>Checks a <see cref="ShardMigrationPlan"/> before any file is opened: versions are named and distinct, and
/// every operation of every version creates or additively changes the one declared table. The versions keep the order
/// they were written in; that order is the order they are applied.</summary>
internal static class ShardMigrationPlans
{
    internal static IReadOnlyList<MigrationContribution> Validated(ShardMigrationPlan plan, ISqlProvider provider)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (string.IsNullOrWhiteSpace(plan.Table) || plan.Contributions is null || plan.Contributions.Count == 0)
            throw Refused("the plan names no table or no version.");
        var versions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var contribution in plan.Contributions)
        {
            if (string.IsNullOrWhiteSpace(contribution.Version) || !versions.Add(contribution.Version))
                throw Refused("a version is empty or named twice.");
            CheckOperations(plan.Table, contribution, provider);
        }
        return plan.Contributions.ToList();
    }

    private static void CheckOperations(string table, MigrationContribution contribution, ISqlProvider provider)
    {
        var nodes = contribution.Nodes?.Invoke(provider)
            ?? throw Refused("a version carries opaque operations; give typed nodes.");
        if (nodes.Count == 0) throw Refused("a version has no operation.");
        foreach (var node in nodes)
            if (!Scoped(table, node))
                throw Refused("an operation is outside the declared table or is not a create or additive change.");
    }

    private static bool Scoped(string table, Node node) => node switch
    {
        CreateTable create => Same(create.Table, table) && (create.Constraints is null || create.Constraints.Count
            == 0),
        AddColumn add => Same(add.Table, table),
        CreateIndex index => Same(index.Table, table),
        _ => false,
    };

    private static bool Same(string left, string right) => string.Equals(left, right,
        StringComparison.OrdinalIgnoreCase);

    private static ShardingRefusedException Refused(string reason) =>
        new(ShardingRefusalKind.InvalidMigrationPlan, "plan", reason);
}
