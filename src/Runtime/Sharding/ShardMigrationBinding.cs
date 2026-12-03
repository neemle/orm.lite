using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>Checks that a plan builds the table the binding maps and the keys the binding addresses rows by: the plan
/// names the bound table and a <c>CREATE TABLE</c> of it declares the routing column not null and the primary key.
/// A table without them would pass the column-name check and then misroute or duplicate rows.</summary>
internal static class ShardMigrationBinding
{
    internal static void Require(ShardMigrationPlan plan, ISqlProvider provider, EntityDescriptor descriptor,
        (ColumnDescriptor Shard, ColumnDescriptor Id) keys)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!Same(plan.Table, descriptor.Table))
            throw Refused("the plan is for a table other than the one the binding maps.");
        var creates = ShardMigrationPlans.Validated(plan, provider).SelectMany(c => c.Nodes!(provider))
            .OfType<CreateTable>().Where(t => Same(t.Table, descriptor.Table)).ToList();
        if (!creates.Any(t => Declares(t, keys.Shard, keys.Id)))
            throw Refused("no version creates the bound table with its routing column and primary key.");
    }

    private static bool Declares(CreateTable create, ColumnDescriptor shard, ColumnDescriptor id)
    {
        var columns = create.Columns.OfType<ColumnDef>().ToList();
        return columns.Any(c => Same(c.Column, shard.Column) && !c.Nullable)
            && columns.Any(c => Same(c.Column, id.Column) && c.PrimaryKey);
    }

    private static bool Same(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static ShardingRefusedException Refused(string reason) =>
        new(ShardingRefusalKind.InvalidMigrationPlan, "plan", reason);
}
