using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator.Orphans;

internal static class OrphanSourceEmitter
{
    internal static void Initialize(InitPlan plan, ImmutableArray<Entity> entities,
        HashSet<(string Entity, string Nav)> blocked)
    {
        var supported = entities.Where(OrphanEligibility.Supported).ToImmutableArray();
        if (!supported.IsEmpty) new OrphanBootstrapEmitter(plan).Emit(supported, blocked);
    }
}
