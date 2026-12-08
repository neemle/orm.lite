// Provenance (ORML-279, FULL, round 1, finding F3): a reviewer-authored test, HELD per section 803.8 in the Unit
// project, where it could not pass: the Unit project compiles with Roslyn 4.8.0 at C# 12, and C# 12 ignores
// [OverloadResolutionPriority(-1)], which the four filtered CreateIndex/CreateUniqueIndex overloads carry to restore
// the binding of two untyped nulls after the table name to the unfiltered overloads. It is placed here, in the Roslyn
// 4.14 harness, where the compiler honours the attribute at C# 13 and the test really runs (ORML-356; the held test
// moved by the owner's decision, option V).
// The ONE edit to the test: its input language version, LanguageVersion.CSharp12 became LanguageVersion.CSharp13, in
// the helper call below (at C# 12 the test cannot pass on any compiler); the Skip and its Held text are gone, and the
// rows, the compiled statements and every assertion are the reviewer's, unchanged. The approval of record for the
// move and that one edit is the owner's chat answer of 2026-12-06 (comment 164c541c, section 701.1). The residual for
// a consumer pinned to LangVersion 12 or lower is the neighbouring class PartialIndexLanguageGateTests.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.OrmLite.Tests.Unit.Roslyn14.Migrations;

public sealed class PartialIndexCompilationAttackTests
{
    [Theory]
    [InlineData("CreateIndex", "null, null")]
    [InlineData("CreateUniqueIndex", "null, null")]
    [InlineData("CreateIndex", "null, default")]
    [InlineData("CreateUniqueIndex", "null, default")]
    public void Existing_null_calls_keep_their_binding(
        string methodName, string arguments)
    {
        var compilation = ConsumerCompilation.Compile(
            $"b.{methodName}(\"i\", \"t\", {arguments});", LanguageVersion.CSharp13);

        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();

        Assert.True(
            errors.Length == 0,
            string.Join(Environment.NewLine, errors.Select(d => d.ToString())));

        var tree = compilation.SyntaxTrees.Single();
        var invocation = tree.GetRoot().DescendantNodes()
            .OfType<InvocationExpressionSyntax>().Single();

        var symbol = Assert.IsAssignableFrom<IMethodSymbol>(
            compilation.GetSemanticModel(tree)
                .GetSymbolInfo(invocation).Symbol);

        Assert.Equal(3, symbol.Parameters.Length);
        Assert.True(symbol.Parameters[2].IsParams);

        var array = Assert.IsAssignableFrom<IArrayTypeSymbol>(
            symbol.Parameters[2].Type);
        Assert.Equal(SpecialType.System_String, array.ElementType.SpecialType);
    }
}
