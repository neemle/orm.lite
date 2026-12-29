using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator.GraphSave;

internal static class SaveNavigationEmitter
{
    internal static IEnumerable<SaveNavigation> All(Entity entity, ImmutableArray<Entity> entities) =>
        References(entity, entities).Concat(Collections(entity, entities)).Concat(Links(entity, entities));

    private static IEnumerable<SaveNavigation> References(Entity entity, ImmutableArray<Entity> entities)
    {
        foreach (var reference in entity.Relations)
        {
            var target = Target(entities, reference.TargetFull);
            if (target is not null && entity.SaveSafety!.SafeReferences.Contains(reference.Nav))
                yield return Make(entity, target, (reference.Nav, "Reference", "Source", reference.FkProp));
        }
    }

    private static IEnumerable<SaveNavigation> Collections(Entity entity, ImmutableArray<Entity> entities)
    {
        foreach (var collection in entity.Collections)
        {
            var target = Target(entities, collection.ChildFull);
            if (target is not null && entity.SaveSafety!.SafeLists.Contains(collection.Nav))
                yield return Make(entity, target, (collection.Nav, "Collection", "Target", collection.InverseFk));
        }
    }

    private static IEnumerable<SaveNavigation> Links(Entity entity, ImmutableArray<Entity> entities)
    {
        foreach (var link in entity.ManyToMany)
        {
            var target = Target(entities, link.OtherFull);
            if (target is not null && entity.SaveSafety!.SafeLists.Contains(link.Nav)
                && OrmGenerator.FirstKey(entity)!.Type == "Uuid" && OrmGenerator.FirstKey(target)!.Type == "Uuid")
                yield return Make(entity, target, (link.Nav, "Link", "None", null));
        }
    }

    private static Entity? Target(ImmutableArray<Entity> entities, string full) =>
        entities.FirstOrDefault(e => e.Full == full && SaveBindingEmitter.Supported(e));

    private static SaveNavigation Make(Entity source, Entity target,
        (string Name, string Kind, string Owner, string? ForeignKey) relation)
    {
        var (name, kind, owner, foreignKey) = relation;
        var runtime = SaveBindingEmitter.Runtime;
        var shape = SaveBindingEmitter.New(Syn.Lite("GraphSaveRelationShape"), SaveBindingEmitter.Literal(name),
            Syn.Qualified(runtime + "GraphSaveRelationKind").Dot(kind),
            Syn.Qualified(runtime + "GraphSaveForeignKeyOwner").Dot(owner),
            foreignKey is null ? Syn.Null : SaveBindingEmitter.Literal(foreignKey));
        var binding = SaveBindingEmitter.New(
            Cs.Generic(runtime + "GraphSaveRelationBinding", Cs.Type(source.Full), Cs.Type(target.Full)),
            shape, SaveBindingEmitter.Selector(Targets(Cs.Id("e").Dot("@" + name), Cs.Type(target.Full), kind)));
        return new SaveNavigation(name, target.Full, binding);
    }

    private static CsExpression Targets(CsExpression member, CsType target, string kind)
    {
        if (kind != "Reference")
            return Cs.Binary(CsOperator.Coalesce, member,
                SaveBindingEmitter.New(Cs.Generic("global::System.Collections.Generic.List", target)));
        var present = new CsExpression(ExpressionKind.Is, "", new Values<CsExpression>(new[] { member }))
        {
            Pattern = new CsPattern(PatternKind.Recursive) { HasProperties = true, Name = "target" },
        };
        var single = SaveBindingEmitter.ArrayOf(target, new[] { Cs.Id("target") });
        var none = Syn.Qualified("global::System.Array").Dot("Empty").OfTypes(target).Of();
        return new CsExpression(ExpressionKind.Conditional, "",
            new Values<CsExpression>(new[] { present, single, none }));
    }
}
