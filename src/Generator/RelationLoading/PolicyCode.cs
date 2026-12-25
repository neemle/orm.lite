using System.Collections.Generic;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.OrmLite.Generator;

internal static class PolicyCode
{
    internal const string Runtime = "global::Neemle.OrmLite.";
    internal const string Task = "global::System.Threading.Tasks.Task";
    internal const string Token = "global::System.Threading.CancellationToken";
    internal const string Options = Runtime + "RelationReadOptions options, " + Token + " ct = default";
    internal static string Identifier(string value) => SyntaxFacts.GetKeywordKind(value) != SyntaxKind.None
        || SyntaxFacts.GetContextualKeywordKind(value) != SyntaxKind.None ? "@" + value : value;
    internal static string Literal(string value) => SymbolDisplay.FormatLiteral(value, true);

    internal static CsExpression LiteralNode(string value) =>
        new(ExpressionKind.Literal, Literal(value), Values<CsExpression>.Empty);

    internal static CsExpression Property(string name) => Cs.Id("e").Dot(Identifier(name));

    internal static CsMethod Method(
        CsType returnType, string name, string[] modifiers, CsBody body, params CsParameter[] parameters) =>
        new(returnType, name)
        {
            Modifiers = new Values<string>(modifiers),
            Parameters = new Values<CsParameter>(parameters),
            Body = body,
        };

    internal static IEnumerable<CsParameter> Source(bool connection)
    {
        yield return new CsParameter(Syn.Context, "db");
        if (connection) yield return new CsParameter(Syn.Connection, "conn");
    }

    internal static IEnumerable<CsParameter> Reading()
    {
        yield return new CsParameter(Syn.Lite("RelationReadOptions"), "options");
        yield return new CsParameter(Syn.Sys("Threading.CancellationToken"), "ct")
        {
            Default = new CsExpression(ExpressionKind.Default, "", Values<CsExpression>.Empty),
        };
    }
}
