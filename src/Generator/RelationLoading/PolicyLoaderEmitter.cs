using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using static Neemle.OrmLite.Generator.PolicyCode;

namespace Neemle.OrmLite.Generator;

internal readonly record struct PolicyLoader(CsMethod? Built, string Unbraced, string[] Names);

internal static class PolicyLoaderEmitter
{
    internal static IEnumerable<PolicyLoader> Members(Entity entity, HashSet<string> existing,
        ImmutableArray<Entity> entities) => References(entity, existing, entities)
            .Concat(Collections(entity, existing, entities)).Concat(Links(entity, existing, entities));

    private static IEnumerable<PolicyLoader> References(Entity entity, HashSet<string> existing,
        ImmutableArray<Entity> entities)
    {
        foreach (var relation in entity.Relations.Where(r => existing.Contains("Load" + r.Nav + "Async")
            && entities.Any(e => e.Full == r.TargetFull && GraphEmitter.Supported(e))))
        {
            if (relation.FkNullable)
            {
                yield return new PolicyLoader(null, Unbraced(entity, relation), [relation.Nav, relation.FkProp]);
                continue;
            }
            var get = Cs.Id(relation.TargetType + "Orm").Dot("GetAsync").Of(
                Cs.Id("db"), Cs.Id("conn"), Property(relation.FkProp), Cs.Id("options"), Cs.Id("ct"));
            var cancel = Cs.Statement(Cs.Id("ct").Dot("ThrowIfCancellationRequested").Of());
            yield return Loader(entity, relation.Nav, true, cancel, Store(relation.Nav, get));
        }
    }

    private static string Unbraced(Entity entity, OrmGenerator.Relation relation)
    {
        var key = "e." + Identifier(relation.FkProp);
        var value = relation.FkValue ? key + ".Value" : key;
        var call = relation.TargetType + "Orm.GetAsync(db, conn, " + value + ", options, ct)";
        var assign = "if (" + key + " is null) e." + Identifier(relation.Nav) + " = null; else e."
            + Identifier(relation.Nav) + " = await " + call + ";";
        return "public static async " + Task + " Load" + relation.Nav + "Async(" + Runtime + "OrmContext db, "
            + "global::System.Data.Common.DbConnection conn, " + entity.Full + " e, " + Options
            + ") { ct.ThrowIfCancellationRequested(); " + assign + " }";
    }

    private static IEnumerable<PolicyLoader> Collections(Entity entity, HashSet<string> existing,
        ImmutableArray<Entity> entities)
    {
        foreach (var collection in entity.Collections.Where(c => existing.Contains("Load" + c.Nav + "Async")
            && entities.Any(e => e.Full == c.ChildFull && GraphEmitter.Supported(e))))
        {
            var match = Cs.Lambda(Cs.Binary(CsOperator.Equal, Cs.Id("c").Dot(Identifier(collection.InverseFk)),
                Property(collection.ParentKey)), Cs.LambdaParameter("c"));
            var query = Cs.Id(collection.ChildType + "Orm").Dot("Query").Of(Cs.Id("db")).Dot("Where").Of(match);
            var load = Syn.Qualified(Runtime + "RelationQueryExtensions").Dot("ToListAsync")
                .Of(query, Cs.Id("options"), Cs.Id("ct"));
            yield return Loader(entity, collection.Nav, false, Store(collection.Nav, load));
        }
    }

    private static IEnumerable<PolicyLoader> Links(Entity entity, HashSet<string> existing,
        ImmutableArray<Entity> entities)
    {
        foreach (var link in entity.ManyToMany.Where(m => existing.Contains("Load" + m.Nav + "Async")
            && entities.Any(e => e.Full == m.OtherFull && GraphEmitter.Supported(e))))
            yield return Linked(entity, link);
    }

    private static PolicyLoader Linked(Entity entity, OrmGenerator.ManyToMany link)
    {
        var key = OrmGenerator.FirstKey(entity)!;
        var other = Cs.Id(link.OtherType + "Orm");
        var read = new CsExpression(ExpressionKind.New, "", new Values<CsExpression>(new[]
        {
            Cs.Id("Descriptor"), LiteralNode(link.Nav), Property(key.Name), other.Dot("Descriptor"), other.Dot("Map"),
        })) { Type = Cs.Generic(Runtime + "LinkedRead", Cs.Type(link.OtherFull)) };
        var load = Syn.Qualified(Runtime + "OrmExec").Dot("LoadLinkedAsync")
            .Of(Cs.Id("db"), Cs.Id("conn"), read, Cs.Id("options"), Cs.Id("ct"));
        return Loader(entity, link.Nav, true, Store(link.Nav, load));
    }

    private static CsStatement Store(string navigation, CsExpression value) =>
        Cs.Statement(Cs.Assign(Property(navigation), Cs.Await(value)));

    private static PolicyLoader Loader(Entity entity, string navigation, bool connection, params CsStatement[] body) =>
        new(Method(Syn.TaskType, "Load" + navigation + "Async", ["public", "static", "async"], new CsBody(body),
            [.. Source(connection), new CsParameter(Cs.Type(entity.Full), "e"), .. Reading()]), "", []);
}
