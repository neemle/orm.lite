using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// Replaces the classes of generated source that do not nest, without Roslyn's rewriter. The rewriter walks every node
/// inside a replaced class with one stack frame per level, and the descriptor of an entity is one call chain with a
/// link per column, so an entity of a few hundred columns (or a single-table family whose root has that many in
/// union) ended in ORMLITE031 InsufficientExecutionStackException. A splice reads the text of each class once, which a
/// call chain does not deepen, and writes the same text the rewriter wrote.
/// </summary>
internal static class SyntaxSplice
{
    internal static CompilationUnitSyntax ReplaceNodes<T>(CompilationUnitSyntax root, IReadOnlyCollection<T> nodes,
        Func<T, SyntaxNode> replacement) where T : SyntaxNode
    {
        var source = root.ToFullString();
        var text = new StringBuilder(source.Length);
        var end = 0;
        foreach (var node in nodes.OrderBy(n => n.FullSpan.Start))
        {
            text.Append(source, end, node.FullSpan.Start - end).Append(replacement(node).ToFullString());
            end = node.FullSpan.End;
        }
        text.Append(source, end, source.Length - end);
        return CSharpSyntaxTree.ParseText(text.ToString()).GetCompilationUnitRoot();
    }
}
