using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using static Neemle.OrmLite.Generator.PolicyCode;

namespace Neemle.OrmLite.Generator;

internal static class PolicyKeyedEmitter
{
    internal static IEnumerable<CsMethod> Members(Entity entity)
    {
        var key = OrmGenerator.FirstKey(entity)!;
        foreach (var bound in new[] { false, true })
        {
            var match = Cs.Lambda(
                Cs.Binary(CsOperator.Equal, Property(key.Name), Cs.Id("key")), Cs.LambdaParameter("e"));
            var query = Cs.Id("Query").Of(Cs.Id("db")).Dot("Where").Of(match);
            CsExpression[] arguments = bound
                ? [query, Cs.Id("conn"), Cs.Id("options"), Cs.Id("ct")]
                : [query, Cs.Id("options"), Cs.Id("ct")];
            var read = Syn.Qualified(Runtime + "RelationQueryExtensions").Dot("FirstOrDefaultAsync").Of(arguments);
            yield return Method(Syn.TaskOf(Cs.Type(entity.Full).Nullable()), "GetAsync", ["public", "static"],
                CsBody.FromExpression(read), [.. Source(bound), new CsParameter(Cs.Type(key.Cs), "key"), .. Reading()]);
        }
    }
}
