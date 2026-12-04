using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// The finite, explicit migration of ONE sharded table: the table name and the versioned contributions that create and
/// then additively change it. It is never collected from the generated registry, so an unrelated table of the same
/// assembly cannot ride along; each contribution may only create the table, add a column to it or add an index on it.
/// </summary>
public sealed record ShardMigrationPlan(string Table, IReadOnlyList<MigrationContribution> Contributions)
{
    /// <summary>The first version: <c>CREATE TABLE</c> of the descriptor's columns, key first as declared.</summary>
    public static ShardMigrationPlan Baseline(EntityDescriptor table, string version)
    {
        ArgumentNullException.ThrowIfNull(table);
        var columns = table.Columns
            .Select(c => (Node)new ColumnDef(c.Column, new TypeRef(c.Type, c.Precision, c.Scale), c.Nullable, c.Key))
            .ToArray();
        var create = new CreateTable(table.Table, NodeList.Create(columns));
        return new ShardMigrationPlan(table.Table, [MigrationContribution.Of(version, Reversibility.Irreversible,
            [create])]);
    }

    /// <summary>The same plan with one more version, applied after the versions already in it.</summary>
    public ShardMigrationPlan Then(string version, params Node[] operations) =>
        this with { Contributions = [.. Contributions, MigrationContribution.Of(version, Reversibility.Irreversible,
            operations)] };
}
