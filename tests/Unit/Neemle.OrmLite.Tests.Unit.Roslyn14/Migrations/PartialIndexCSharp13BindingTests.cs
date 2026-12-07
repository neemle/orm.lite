using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.OrmLite.Tests.Unit.Roslyn14.Migrations;

// ORML-356, post-DEV verification. docs/migrations.md and the CHANGELOG say that a key spelled as an array creation binds
// at every language version and that from C# 13 the collection-expression key next to a filter binds too. The Unit tier
// pins the C# 12 half on Roslyn 4.8.0 (PartialIndexDocsExampleTests); this class pins the C# 13 half on the compiler that
// can. It pins a fact of the language version, not of the attribute: measured with the four [OverloadResolutionPriority]
// attributes removed, every row here still binds (C# 13 ranks the string[] collection above IndexTerm[] by itself), so the
// rows would not go red in that mutant; the two-null theory of PartialIndexCompilationAttackTests is the attribute's proof.
public sealed class PartialIndexCSharp13BindingTests
{
    [Theory(DisplayName = "a key next to a filter binds the filtered overload of its key type at C# 13, spelled as a collection expression or as an array")]
    [InlineData("[\"email\"]", "string[]")]
    [InlineData("new[] { \"email\" }", "string[]")]
    [InlineData("new string[] { \"email\" }", "string[]")]
    [InlineData("new IndexTerm[] { IndexTerm.Asc(\"email\") }", "Neemle.OrmLite.IndexTerm[]")]
    [InlineData("new[] { IndexTerm.Asc(\"email\") }", "Neemle.OrmLite.IndexTerm[]")]
    [InlineData("[IndexTerm.Asc(\"email\")]", "Neemle.OrmLite.IndexTerm[]")]
    public void A_key_with_a_filter_binds(string key, string keyType)
    {
        var compilation = ConsumerCompilation.Compile(
            $"b.CreateUniqueIndex(\"i\", \"t\", {key}, IndexCondition.Null(\"deleted_at\"));", LanguageVersion.CSharp13);

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));

        var tree = compilation.SyntaxTrees.Single();
        var invocation = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().First();
        var method = Assert.IsAssignableFrom<IMethodSymbol>(compilation.GetSemanticModel(tree).GetSymbolInfo(invocation).Symbol);

        Assert.Equal(4, method.Parameters.Length);
        Assert.Equal(keyType, method.Parameters[2].Type.ToDisplayString());
        Assert.Equal("Neemle.OrmLite.IndexCondition[]", method.Parameters[3].Type.ToDisplayString());
    }
}
