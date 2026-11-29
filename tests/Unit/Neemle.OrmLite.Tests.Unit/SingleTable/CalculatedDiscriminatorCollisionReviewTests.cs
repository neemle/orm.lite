// Provenance (§3.3): ORML-123, FULL pass, round 2 (fresh FULL pass at a4ce5f6); reviewer-authored, placed unchanged.
// HELD (§803.8): routing record a762322b on ORML-123 -> ORML-242 owes the redesign. The only edits are this header and
// the Skip; the test is allow-listed in tests/unit-allowlist.txt. Remove both when ORML-242 lands; it must then pass.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class CalculatedDiscriminatorCollisionReviewTests
{
    [Fact(Skip = "HELD: §803.8 routing record a762322b -> ORML-242")]
    public void A_calculated_alias_cannot_be_the_discriminator_column()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("review_calculated_kind_collision", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";

                [CalculatedLower(nameof(Text))]
                [Column("kind")]
                public string Normalized { get; set; } = "";
            }

            [Variant("a")]
            public sealed class A : R { }
            """);

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "ORMLITE052" &&
            d.Severity == DiagnosticSeverity.Error);
    }
}
