// Provenance (§3.3): ORML-123, FULL pass, round 2 (fresh FULL pass at a4ce5f6); reviewer-authored, placed unchanged.
// HELD (§803.8): routing record a762322b on ORML-123 -> ORML-241 owes the redesign. The only edits are this header and
// the Skip; the test is allow-listed in tests/unit-allowlist.txt. Remove both when ORML-241 lands; it must then pass.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class HiddenKeyFieldReviewTests
{
    [Fact(Skip = "HELD: §803.8 routing record a762322b -> ORML-241")]
    public void A_field_cannot_redirect_the_inherited_key_mapping()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("review_hidden_key_field", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
            }

            [Variant("a")]
            public sealed class A : R
            {
                public new Guid Id;
            }
            """);

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "ORMLITE055" &&
            d.Severity == DiagnosticSeverity.Error);
    }
}
