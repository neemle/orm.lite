using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator.GraphSave;

internal sealed class SaveSourceEmitter(ImmutableArray<Entity> entities, PolicySourceEmitter policy)
{
    internal IEnumerable<CsMember> Members(Entity entity, CsTypeDeclaration built)
    {
        if (!SaveBindingEmitter.Supported(entity)) return [];
        var relations = SaveNavigationEmitter.All(entity, entities).ToArray();
        var reserved = BuiltNames.Of([built]).Concat(policy.Inserted(entity)).ToArray();
        return [SaveBindingEmitter.Registration(entity, relations),
            .. SaveTokenEmitter.Members(entity, relations, reserved)];
    }

    internal void Initialize(InitPlan plan)
    {
        var groups = entities.Where(SaveBindingEmitter.Supported).Chunk(20).ToArray();
        for (var i = 0; i < groups.Length; i++)
            plan.Phase("RegisterSave" + i, groups[i]
                .Select(e => Cs.Statement(Cs.Id(e.Type + "Orm").Dot("RegisterSave").Of())));
    }
}
