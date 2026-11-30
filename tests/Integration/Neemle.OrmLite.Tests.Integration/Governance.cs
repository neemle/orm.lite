using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration;

// An entity with a relation-loading policy registered: its reads go through the policy, so a read that cannot honour
// the policy refuses.
public sealed record Governed(long Id, long? ParentId);

internal static class Governance
{
    static Governance()
    {
        var descriptor = EntityDescriptor.Of(typeof(Governed).FullName!, "governed", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("ParentId", "parent_id", ColumnType.Int64, true, false);
        OrmMeta.Register<Governed>(descriptor);
        GraphModel.Register(new GraphEntityBinding<Governed>(descriptor, Map, new GraphKeyBinding<Governed, long>("id", g => g.Id)));
        RelationPolicies.Register<Governed>(new GraphLimits(new GraphTraversalLimits(1, 1, 1), new GraphWorkLimits(1, 1, 1)));
    }

    // Runs the registration above (a method group alone does not).
    internal static Query<Governed> Query(OrmContext db) => new(db, Map);

    internal static Governed Map(DbDataReader r) => new(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt64(1));
}
