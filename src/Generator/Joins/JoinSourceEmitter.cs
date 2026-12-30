using System.Collections.Immutable;
using System.Linq;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator.Joins;

internal static class JoinSourceEmitter
{
    internal static void Initialize(InitPlan plan, ImmutableArray<Entity> entities)
    {
        var groups = entities.Where(JoinCodecEmitter.Supported).SelectMany(JoinCodecEmitter.Statements)
            .Chunk(4).ToArray();
        for (var i = 0; i < groups.Length; i++) plan.Phase("RegisterJoin" + i, groups[i]);
    }
}
