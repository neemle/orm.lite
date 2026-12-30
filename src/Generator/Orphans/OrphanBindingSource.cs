using Microsoft.CodeAnalysis.CSharp;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator.Orphans;

internal static class OrphanBindingSource
{
    internal const string Runtime = "global::Neemle.OrmLite.";

    internal static CsMethod Factory(Entity entity, string method)
    {
        var key = OrmGenerator.FirstKey(entity)!;
        var orm = Cs.Id(entity.Type + "Orm");
        var selector = Cs.Lambda(Cs.Id("e").Dot("@" + key.Name), Cs.LambdaParameter("e")) with { IsStatic = true };
        var binding = new CsExpression(ExpressionKind.New, "",
            new Values<CsExpression>(new[] { orm.Dot("Descriptor"), orm.Dot("Values"), selector }));
        var type = Cs.Generic(Runtime + "OrphanEntityBinding", Cs.Type(entity.Full), Cs.Type(key.Cs));
        return new CsMethod(type, method)
        {
            Modifiers = new Values<string>(new[] { "private", "static" }),
            Body = CsBody.FromExpression(binding),
        };
    }

    internal static CsStatement EntityRegistration(string method) =>
        Cs.Statement(Syn.Qualified(Runtime + "OrphanModel").Dot("RegisterEntity").Of(Cs.Id(method).Call()));

    internal static CsStatement Collection(OrphanCollectionModel collection, string parent, string child)
    {
        var shape = new CsExpression(ExpressionKind.New, "", new Values<CsExpression>(new[]
        {
            Text(collection.Navigation), Text(collection.OwnerProperty),
        })) { Type = Syn.Lite("OrphanCollectionShape") };
        return Cs.Statement(Syn.Qualified(Runtime + "OrphanModel").Dot("RegisterCollection")
            .Of(Cs.Id(parent).Call(), Cs.Id(child).Call(), shape));
    }

    private static CsExpression Text(string value) =>
        new(ExpressionKind.Literal, SymbolDisplay.FormatLiteral(value, true), Values<CsExpression>.Empty);
}
