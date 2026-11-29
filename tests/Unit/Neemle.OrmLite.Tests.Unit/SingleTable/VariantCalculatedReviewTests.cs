// Provenance (§3.3): ORML-123, FULL pass, round 1 (fresh FULL pass at ccc1cad); reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class VariantCalculatedReviewTests
{
    [Fact]
    public void Variant_calculation_missing_from_root_projection_is_rejected()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("review_variant_calculated", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
            }

            [Variant("a")]
            public sealed class A : R
            {
                public string Text { get; set; } = "";

                [CalculatedLower(nameof(Text))]
                public string Normalized { get; set; } = "";
            }
            """);

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "ORMLITE055" &&
            d.Severity == DiagnosticSeverity.Error);
    }
}
