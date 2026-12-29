// Provenance (§3.3): ORML-113, FULL, round 1 (§803) - reviewer-authored, screened by QA (triage e45e083a).
// F1 (SEC-113-02) and F2 (SEC-113-01) are committed with assertions unchanged. F5 is HELD (§803.8): it
// carries a Skip naming the item that owes its redesign (ORML-177) and is allow-listed in
// tests/unit-allowlist.txt; it is not weakened. F3 exercised the in-flight check of the row-history guard and went with it
// (ORML-175). The reviewer withdrew F4, so it is not committed. The only edits are
// this header, the HELD Skip marker and the removal of F4 with the one using only it needed.
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Orphans;

[Collection("Graph")]
public sealed class OrphanAttackReviewRenderingTests
{
    // HELD markers (§803.8): each names the routing record and the item owing the redesign. Remove the Skip when that
    // item lands; the test then runs unchanged and must PASS as an ordinary regression guard.
    private const string F5Held = "HELD (§803.8): ORML-177 owes the redesign. The orphan emitters parse "
        + "generated C# with Roslyn instead of building it through Composer "
        + "(§803 ORML-113 FULL 3daf6e6a round 1, triage e45e083a).";

    [Theory(Skip = F5Held)]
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
