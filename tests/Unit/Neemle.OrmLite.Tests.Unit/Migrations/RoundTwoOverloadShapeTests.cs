// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header and the selection of the OUTERMOST invocation (First instead of Single: the reviewer helper threw on a call that holds a nested invocation, before any assertion ran; no assertion, input or expectation is changed).
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Round two, dimension E: the binding of CreateIndex call shapes at C# 12. Roslyn 4.8 ignores OverloadResolutionPriority, so
// C# 13 and 14 binding is not run here (see the UNABLE notice for E).
public sealed class RoundTwoOverloadShapeTests
{
    [Fact(DisplayName = "IndexMethod.BTree with no terms binds the method overload and compiles")]
    public void Btree_alone_binds_the_method_overload()
    {
        var compilation = Compile("b.CreateIndex(\"i\", \"t\", IndexMethod.BTree);");

        Assert.Empty(ErrorIds(compilation));
        var method = Assert.IsAssignableFrom<IMethodSymbol>(Bound(compilation));
        Assert.Equal(4, method.Parameters.Length);
        Assert.Equal("Neemle.OrmLite.IndexMethod", method.Parameters[2].Type.ToDisplayString());
    }

    [Fact(DisplayName = "a method with an index term binds the method overload")]
    public void Method_with_term_binds_the_method_overload()
    {
        var compilation = Compile("b.CreateIndex(\"i\", \"t\", IndexMethod.BTree, IndexTerm.Asc(\"a\"));");

        Assert.Empty(ErrorIds(compilation));
        Assert.Equal(4, Assert.IsAssignableFrom<IMethodSymbol>(Bound(compilation)).Parameters.Length);
    }

    [Fact(DisplayName = "a method followed by string columns binds the method overload through the implicit string conversion")]
    public void Method_with_string_columns_binds_the_method_overload()
    {
        var compilation = Compile("b.CreateIndex(\"i\", \"t\", IndexMethod.Inverted(InvertedOperatorClass.TrigramText), \"a\", \"b\");");

        Assert.Empty(ErrorIds(compilation));
        Assert.Equal(4, Assert.IsAssignableFrom<IMethodSymbol>(Bound(compilation)).Parameters.Length);
    }

    [Fact(DisplayName = "a typed default(IndexMethod) followed by an index term binds the method overload")]
    public void Typed_default_method_binds_the_method_overload()
    {
        var compilation = Compile("b.CreateIndex(\"i\", \"t\", default(IndexMethod), IndexTerm.Asc(\"a\"));");

        Assert.Empty(ErrorIds(compilation));
        Assert.Equal(4, Assert.IsAssignableFrom<IMethodSymbol>(Bound(compilation)).Parameters.Length);
    }

    [Fact(DisplayName = "a collection expression of terms binds the existing IndexTerm[] overload, not the method overload")]
    public void Collection_expression_binds_the_existing_overload()
    {
        var compilation = Compile("b.CreateIndex(\"i\", \"t\", [IndexTerm.Asc(\"a\")]);");

        Assert.Empty(ErrorIds(compilation));
        var method = Assert.IsAssignableFrom<IMethodSymbol>(Bound(compilation));
        Assert.Equal(3, method.Parameters.Length);
        Assert.Equal("Neemle.OrmLite.IndexTerm[]", method.Parameters[2].Type.ToDisplayString());
    }

    [Fact(DisplayName = "named terms without a method binds the existing IndexTerm[] overload")]
    public void Named_terms_bind_the_existing_overload()
    {
        var compilation = Compile("b.CreateIndex(name: \"i\", table: \"t\", terms: new IndexTerm[] { IndexTerm.Asc(\"a\") });");

        Assert.Empty(ErrorIds(compilation));
        Assert.Equal(3, Assert.IsAssignableFrom<IMethodSymbol>(Bound(compilation)).Parameters.Length);
    }

    [Fact(DisplayName = "named method and terms bind the method overload")]
    public void Named_method_binds_the_method_overload()
    {
        var compilation = Compile("b.CreateIndex(\"i\", \"t\", method: IndexMethod.BTree, terms: new IndexTerm[] { IndexTerm.Asc(\"a\") });");

        Assert.Empty(ErrorIds(compilation));
        Assert.Equal(4, Assert.IsAssignableFrom<IMethodSymbol>(Bound(compilation)).Parameters.Length);
    }

    [Fact(DisplayName = "the old string-column overload still binds with two strings")]
    public void Old_string_columns_keep_their_binding()
    {
        var compilation = Compile("b.CreateIndex(\"i\", \"t\", \"a\", \"b\");");

        Assert.Empty(ErrorIds(compilation));
        var method = Assert.IsAssignableFrom<IMethodSymbol>(Bound(compilation));
        Assert.Equal(3, method.Parameters.Length);
        Assert.Equal("string[]", method.Parameters[2].Type.ToDisplayString());
    }

    [Fact(DisplayName = "a null literal as the third argument is ambiguous at C# 12, as it was before the overload")]
    public void Null_literal_is_ambiguous()
    {
        var compilation = Compile("b.CreateIndex(\"i\", \"t\", null!);");

        Assert.Contains("CS0121", ErrorIds(compilation));
    }

    [Fact(DisplayName = "the literal default followed by an index term is CS0121 at C# 12: the documented residual, not a silent rebind")]
    public void Default_literal_then_term_is_the_documented_residual()
    {
        var compilation = Compile("b.CreateIndex(\"i\", \"t\", default, IndexTerm.Asc(\"a\"));");

        Assert.Contains("CS0121", ErrorIds(compilation));
    }

    private static CSharpCompilation Compile(string call)
    {
        var platform = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var references = platform
            .Append(typeof(MigrationBuilder).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray();
        var source = "using Neemle.OrmLite;\n"
            + "public static class Consumer {\n"
            + "  public static void Run(MigrationBuilder b) {\n    " + call + "\n  }\n}\n";
        return CSharpCompilation.Create(
            "RoundTwoConsumer",
            new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12)) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static string[] ErrorIds(CSharpCompilation compilation) =>
        compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id)
            .ToArray();

    private static IMethodSymbol? Bound(CSharpCompilation compilation)
    {
        var tree = compilation.SyntaxTrees.Single();
        var invocation = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().First();
        return compilation.GetSemanticModel(tree).GetSymbolInfo(invocation).Symbol as IMethodSymbol;
    }
}
