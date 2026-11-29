// Provenance (§3.3): ORML-123, FULL pass, round 1 (new fresh FULL pass at bb1aeac); reviewer-authored, placed unchanged.
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class PlainNonColumnOverrideReviewTests
{
    [Theory]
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
