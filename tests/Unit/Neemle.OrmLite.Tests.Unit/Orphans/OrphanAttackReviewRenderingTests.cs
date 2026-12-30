// Provenance (§3.3): ORML-113, FULL, round 1 (§803) - reviewer-authored, screened by QA (triage e45e083a).
// F1 (SEC-113-02), F2 (SEC-113-01) and F5 are committed with assertions unchanged; F5 was HELD (§803.8) until
// ORML-177 built the orphan emitters through Composer. F3 exercised the in-flight check of the row-history guard and
// went with it (ORML-175). The reviewer withdrew F4, so it is not committed. The only edits are
// this header and the removal of F4 with the one using only it needed.
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Orphans;

[Collection("Graph")]
public sealed class OrphanAttackReviewRenderingTests
{
    [Theory]
    [InlineData("OrphanBootstrapEmitter.cs")]
    [InlineData("OrphanSourceEmitter.cs")]
    public void F5_Orphan_emission_must_not_parse_generated_csharp(string file)
    {
        // Standard tests/Unit/Neemle.OrmLite.Tests.Unit/bin/{configuration}/net10.0 output location.
        // Reads repository source only; emits no assembly or generated file.
        var root = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "../../../../../.."));
        var path = Path.Combine(root, "src", "Generator", "Orphans", file);
        Assert.True(File.Exists(path), "Run from the standard Unit project output.");

        var syntax = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
        var forbidden = syntax.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Select(call => call.Expression.ToString())
            .Where(name => name is
                "SyntaxFactory.ParseStatement"
                or "SyntaxFactory.ParseMemberDeclaration"
                or "CSharpSyntaxTree.ParseText")
            .ToArray();

        Assert.Empty(forbidden);
    }
}
