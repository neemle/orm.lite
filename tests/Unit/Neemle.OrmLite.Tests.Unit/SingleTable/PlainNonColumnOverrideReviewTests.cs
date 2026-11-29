// Provenance (§3.3): ORML-123, FULL pass, round 1 (new fresh FULL pass at bb1aeac); reviewer-authored, placed unchanged.
// HELD (§803.8): routing record 04bf12f3 on ORML-123 -> ORML-257 owes the decision. TL ruling f4a7c765 sets the
// contract to ALLOW, which needs user approval to remove SingleTableGeneratorTests rows :161 and :162 (§701.1). The only
// edits are this header and the Skip; the test is allow-listed in tests/unit-allowlist.txt. Remove both when ORML-257
// lands; it must then pass.
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class PlainNonColumnOverrideReviewTests
{
    [Theory(Skip = "HELD: §803.8 routing record 04bf12f3 -> ORML-257")]
    [InlineData("[NotAColumn]")]
    [InlineData("[CalculatedLower(nameof(Text))]")]
    public void Plain_override_keeps_the_root_mapping(string attribute)
    {
        var run = MappingGenerator.Run($$"""
            [SingleTable("review_plain_override", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";

                {{attribute}}
                public virtual string Derived { get; set; } = "";
            }

            [Variant("a")]
            public sealed class A : R
            {
                public override string Derived { get; set; } = "";
            }
            """);

        Assert.Empty(run.Diagnostics);
        var assembly = run.Load();
        var variant = new GeneratedApi(assembly, "A");

        Assert.DoesNotContain(variant.Descriptor.Columns,
            c => c.Property == "Derived");
    }
}
