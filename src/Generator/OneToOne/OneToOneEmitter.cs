using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator;

internal static class OneToOneEmitter
{
    private const string Runtime = "global::Neemle.OrmLite.";

    internal static CsExpression Describe(CsExpression descriptor, Entity entity)
    {
        foreach (var p in entity.OneToOnePairs.Where(p => p.OwnerFull == entity.Full))
        {
            var owner = New("OneToOneOwner", Syn.Str(p.OwnerFull), Syn.Str(p.Intent.ForeignKey),
                Syn.Str(p.ForeignKeyColumn));
            var target = New("OneToOneTarget", Syn.Str(p.PrincipalFull), Syn.Str(p.PrincipalKeyColumn),
                Syn.Str(p.Intent.Navigation), Syn.Str(p.Intent.Inverse));
            var constraints = New("OneToOneConstraints", Syn.Str(p.ForeignKeyName), Syn.Str(p.Intent.UniqueName),
                Cs.Id("Nodes").Dot("ReferentialAction").Dot(Action(p.Action)));
            descriptor = descriptor.Dot("OneToOne").Of(New("OneToOneDescriptor", owner, target, constraints));
        }
        return descriptor;
    }

    private static CsExpression New(string type, params CsExpression[] values) =>
        new(ExpressionKind.New, "", new Values<CsExpression>(values)) { Type = Syn.Lite(type) };

    private static string Action(int action) => action switch
    { 0 => "NoAction", 1 => "Restrict", 2 => "Cascade", _ => "SetNull" };

    internal static IEnumerable<CsMember> Members(Entity entity, CsTypeDeclaration built)
    {
        foreach (var pair in entity.OneToOnePairs)
            foreach (var unit in new[] { false, true })
                yield return new OneToOneLoader(entity, pair, unit).Method();
    }

    internal static void Initialize(InitPlan plan, ImmutableArray<Entity> entities)
    {
        var paired = entities.Where(e => !e.OneToOnePairs.IsEmpty).ToArray();
        if (paired.Length == 0) return;
        foreach (var e in paired)
            plan.Run(Cs.Statement(Syn.Qualified(Runtime + "OneToOneReadGuard").Dot("Register")
                .OfTypes(Cs.Type(e.Full)).Of(Cs.Id(e.Type + "Orm").Dot("Map"))));
        plan.Split(20, index => "InitPhase" + index);
    }
}
