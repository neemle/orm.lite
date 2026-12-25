using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.OrmLite.Tests;

internal static class GeneratedSyntax
{
    internal static ClassDeclarationSyntax? Declaration(SyntaxNode root, string name) =>
        root.DescendantNodes().OfType<ClassDeclarationSyntax>().SingleOrDefault(c => c.Identifier.ValueText == name);
}
