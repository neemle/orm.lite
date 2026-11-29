// Provenance (§3.3): ORML-123, FULL pass, round 2 (fresh FULL pass at a4ce5f6); reviewer-authored, placed unchanged.
// HELD (§803.8): routing record a762322b on ORML-123 -> ORML-243 owes the redesign. The only edits are this header and
// the Skip; the test is allow-listed in tests/unit-allowlist.txt. Remove both when ORML-243 lands; it must then pass.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class HiddenCalculatedPropertyReviewTests
{
    [Fact(Skip = "HELD: §803.8 routing record a762322b -> ORML-243")]
    public void A_variant_cannot_replace_a_root_calculation_by_name()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("review_hidden_calculation", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";

                [CalculatedLower(nameof(Text))]
                public string Low { get; set; } = "";
            }

            [Variant("a")]
            public sealed class A : R
            {
                public string Other { get; set; } = "";

                [CalculatedLower(nameof(Other))]
                [Column("a_low")]
                public new string Low { get; set; } = "";
            }
            """);

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "ORMLITE055" &&
            d.Severity == DiagnosticSeverity.Error);
    }
}
