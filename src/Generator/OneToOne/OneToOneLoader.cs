using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;

namespace Neemle.OrmLite.Generator;

internal sealed class OneToOneLoader(Entity entity, OneToOneModel pair, bool unit)
{
    private const string Runtime = "global::Neemle.OrmLite.";
    private bool Owner => entity.Full == pair.OwnerFull;
    private string Navigation => Owner ? pair.Intent.Navigation : pair.Intent.Inverse;
    private string Target => Owner ? pair.PrincipalToken : pair.OwnerToken;
    private string TargetType => Owner ? pair.PrincipalFull : pair.OwnerFull;
    private string Property => Owner ? pair.Intent.ForeignKey : pair.PrincipalKeyProperty;

    internal CsMethod Method() => new(Syn.TaskType, "Load" + Navigation + "Async")
    {
        Modifiers = new Values<string>(new[] { "public", "static", "async" }),
        Parameters = new Values<CsParameter>(Parameters()),
        Body = new CsBody(Statements().ToArray()),
    };

    private IEnumerable<CsParameter> Parameters()
    {
        yield return new CsParameter(Syn.Context, "db");
        yield return unit
            ? new CsParameter(Syn.Lite("UnitOfWork"), "unit")
            : new CsParameter(Syn.Connection, "conn");
        yield return new CsParameter(Cs.Type(entity.Full), "e");
        yield return new CsParameter(Syn.Sys("Threading.CancellationToken"), "ct")
        {
            Default = new CsExpression(ExpressionKind.Default, "", Values<CsExpression>.Empty),
        };
    }

    private IEnumerable<CsStatement> Statements()
    {
        yield return Cs.Statement(Syn.Qualified(Runtime + "OneToOneReadGuard").Dot("Require")
            .Of(Cs.Id("e"), Literal(Navigation)));
        yield return Cs.Statement(Cs.Id("ct").Dot("ThrowIfCancellationRequested").Of());
        if (Owner && pair.Nullable) yield return Absent();
        yield return new CsStatement(StatementKind.Local, Cs.Await(Lookup()), "value") { IsVar = true };
        yield return Cs.Statement(Cs.Assign(Member(Navigation), Cs.Id("value")));
    }

    private CsStatement Absent()
    {
        var missing = new CsExpression(ExpressionKind.Is, "", new Values<CsExpression>(new[] { Member(Property) }))
        {
            Pattern = Cs.ConstantPattern(Syn.Null),
        };
        return Cs.If(missing, Cs.Body(Cs.Statement(Cs.Assign(Member(Navigation), Syn.Null)), Cs.Return()));
    }

    private CsExpression Lookup()
    {
        var scope = unit
            ? New("OneToOneReadScope", Cs.Id("db"), Cs.Id("unit").Dot("Connection"), Cs.Id("unit").Dot("Transaction"))
            : New("OneToOneReadScope", Cs.Id("db"), Cs.Id("conn"), Syn.Null);
        var direction = Owner ? "OwnerToPrincipal" : "PrincipalToOwner";
        var column = Owner ? pair.PrincipalKeyColumn : pair.ForeignKeyColumn;
        var orm = Cs.Id(Target + "Orm");
        var target = New("OneToOneLookupTarget", orm.Dot("Descriptor"), Literal(column), Literal(Navigation),
            Syn.Qualified(Runtime + "OneToOneDirection").Dot(direction));
        var key = Owner && pair.NullableValue
            ? Member(Property).Dot("Value")
            : new CsExpression(ExpressionKind.NullForgiving, "", new Values<CsExpression>(new[] { Member(Property) }));
        var lookup = new CsExpression(ExpressionKind.New, "",
            new Values<CsExpression>(new[] { target, key, orm.Dot("Map") }))
        {
            Type = Cs.Generic(Runtime + "OneToOneLookup", Cs.Type(TargetType), Cs.Type(pair.KeyType)),
        };
        return Syn.Qualified(Runtime + "OneToOneRows").Dot("ReadAsync").Of(scope, lookup, Cs.Id("ct"));
    }

    private static CsExpression New(string type, params CsExpression[] arguments) =>
        new(ExpressionKind.New, "", new Values<CsExpression>(arguments)) { Type = Syn.Lite(type) };

    private static CsExpression Member(string name) => Cs.Id("e").Dot(Identifier(name));

    private static CsExpression Literal(string value) =>
        new(ExpressionKind.Literal, SymbolDisplay.FormatLiteral(value, true), Values<CsExpression>.Empty);

    private static string Identifier(string value) => SyntaxFacts.GetKeywordKind(value) == SyntaxKind.None
        ? value : "@" + value;
}
