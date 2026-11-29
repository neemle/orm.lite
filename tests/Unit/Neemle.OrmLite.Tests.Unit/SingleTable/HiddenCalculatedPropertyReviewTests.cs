// Provenance (§3.3): ORML-123, FULL pass, round 2 (fresh FULL pass at a4ce5f6); reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class HiddenCalculatedPropertyReviewTests
{
    [Fact]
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
