using System;
using System.Collections.Generic;
using Neemle.CSharpComposer.Model;

namespace Neemle.OrmLite.Generator;

internal static class BuiltNames
{
    private static readonly char[] Separators = ['.', ':'];

    internal static IEnumerable<string> Of(IEnumerable<CsNode> roots)
    {
        var pending = new Stack<CsNode>(roots);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (Written(node) is { } name)
                foreach (var part in name.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
                    yield return part.TrimStart('@');
            foreach (var child in node.Children) pending.Push(child);
        }
    }

    private static string? Written(CsNode node) => node switch
    {
        CsMember member => member.Name,
        CsExpression
        {
            Kind: ExpressionKind.Identifier or ExpressionKind.Member or ExpressionKind.Argument or ExpressionKind.Declaration
        } expression => expression.Text,
        CsType type => type.Name,
        CsParameter parameter => parameter.Name,
        CsLambdaParameter parameter => parameter.Name,
        CsStatement
        {
            Kind: StatementKind.Local or StatementKind.ForEach or StatementKind.Label or StatementKind.Goto
                or StatementKind.Break or StatementKind.Continue
        } statement => statement.Text,
        CsSymbol symbol => symbol.Name,
        CsSymbolOptions options => options.Into,
        CsInstructionOptions options => options.Name,
        CsVariableDeclarator variable => variable.Name,
        CsPattern pattern => pattern.Name,
        CsCatch handler => handler.Name,
        CsQueryClause clause => string.Join('.', clause.Name, clause.Into),
        TypeParameter parameter => parameter.Name,
        TupleElement element => element.Name,
        AttributeArgument argument => argument.Name,
        _ => null,
    };
}
