// Provenance (§3.3): ORML-123, FULL pass, round 2; reviewer-authored, placed unchanged.
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class OverriddenKeyReviewTests
{
    [Fact]
    public void Overridden_root_key_remains_the_variant_key()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("review_override_key", "kind")]
            public abstract class R
            {
                [Key]
                [Column("entity_code")]
                public abstract Guid Code { get; set; }

                public string Text { get; set; } = "";
            }

            [Variant("a")]
            public sealed class A : R
            {
                public override Guid Code { get; set; }
            }
            """);

        var assembly = run.Load();
        var root = new GeneratedApi(assembly, "R").Descriptor;
        var variant = new GeneratedApi(assembly, "A").Descriptor;

        Assert.Equal("entity_code", root.SoleKey?.Column);
        Assert.Equal("entity_code", variant.SoleKey?.Column);
    }
}
