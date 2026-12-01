// Provenance (§3.3): ORML-123, FULL pass, round 2 (new fresh FULL pass at 551b149); reviewer-authored, placed unchanged.
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class IdenticalAttributedOverrideReviewTests
{
    [Fact]
    public void An_identically_mapped_override_is_allowed()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("review_identical_override", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }

                [Column("stored_text")]
                public virtual string Text { get; set; } = "";
            }

            [Variant("a")]
            public sealed class A : R
            {
                [Column("stored_text")]
                public override string Text { get; set; } = "";
            }
            """);

        Assert.Empty(run.Diagnostics);
        var assembly = run.Load();

        Assert.Equal("stored_text",
            new GeneratedApi(assembly, "R").Descriptor.ColumnOf("Text"));
        Assert.Equal("stored_text",
            new GeneratedApi(assembly, "A").Descriptor.ColumnOf("Text"));
    }
}
