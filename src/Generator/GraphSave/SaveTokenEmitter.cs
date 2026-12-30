using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator.GraphSave;

internal static class SaveTokenEmitter
{
    internal static IEnumerable<CsMember> Members(Entity entity, SaveNavigation[] relations,
        IEnumerable<string> reservedNames)
    {
        var names = relations.Select(r => r.Name).Concat(reservedNames).ToHashSet(StringComparer.Ordinal);
        var container = "__GraphSaveTokens";
        while (names.Contains(container)) container += "_";
        var type = Cs.Type(container);
        yield return new CsProperty(type, "SaveRelations")
        {
            Modifiers = new Values<string>(new[] { "public", "static" }),
            Accessors = new Values<CsAccessor>(new[] { new CsAccessor("get") }),
            Initializer = SaveBindingEmitter.New(type),
        };
        var constructor = new CsConstructor(container) { Modifiers = new Values<string>(new[] { "internal" }) };
        yield return new CsTypeDeclaration(TypeKind.Class, container)
        {
            Modifiers = new Values<string>(new[] { "public", "sealed" }),
            Members = new Values<CsMember>(new CsMember[] { constructor }
                .Concat(relations.Select(r => Token(entity, r)))),
        };
    }

    private static CsMember Token(Entity entity, SaveNavigation relation)
    {
        var source = Cs.Type(entity.Full);
        var target = Cs.Type(relation.Target);
        var edge = Syn.Qualified(SaveBindingEmitter.Runtime + "SaveRelations").Dot("Edge")
            .OfTypes(source, target).Of(SaveBindingEmitter.Literal(relation.Name));
        return new CsProperty(Cs.Generic(SaveBindingEmitter.Runtime + "SaveRelation", source, target),
            "@" + relation.Name)
        {
            Modifiers = new Values<string>(new[] { "public" }),
            Expression = edge,
        };
    }
}
