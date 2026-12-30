using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using static Neemle.OrmLite.Generator.PolicyCode;

namespace Neemle.OrmLite.Generator;

internal static class PolicyRegistrationEmitter
{
    internal static bool Registers(Entity entity) =>
        entity.LoadingPolicy is { } policy && policy.Limits.Length == 6 && policy.Issues.IsEmpty;

    internal static CsMethod? Member(Entity entity)
    {
        if (entity.LoadingPolicy is not { } policy || !Registers(entity)) return null;
        var values = policy.Limits.Select(value => Cs.Literal(value)).ToArray();
        var limits = Syn.CreateLite("GraphLimits",
            Syn.CreateLite("GraphTraversalLimits", values.Take(3).ToArray()),
            Syn.CreateLite("GraphWorkLimits", values.Skip(3).ToArray()));
        var policies = policy.Declarations.Select(d => Syn.Qualified(Runtime + "RelationPolicy")
            .OfTypes(Cs.Type(entity.Full)).Dot("For").Of(
                Cs.Id("Paths").Dot(Identifier(d.Navigation)),
                Syn.Qualified(Runtime + "RelationLoadMode").Dot(new[] { "Explicit", "Eager", "Lazy" }[d.Mode])));
        var register = Syn.Qualified(Runtime + "RelationPolicies").Dot("Register").OfTypes(Cs.Type(entity.Full))
            .Of([limits, .. policies]);
        return Method(Cs.Void, "RegisterPolicies", ["internal", "static"], new CsBody(Cs.Statement(register)));
    }
}
