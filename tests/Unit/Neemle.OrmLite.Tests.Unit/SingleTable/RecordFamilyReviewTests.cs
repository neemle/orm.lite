// Provenance (§3.3): ORML-123, FULL pass, round 2 (new fresh FULL pass at 551b149); reviewer-authored, placed unchanged.
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class RecordFamilyReviewTests
{
    [Fact]
    public void Record_class_families_receive_repositories()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("review_record_family", "kind")]
            public abstract record class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
            }

            [Variant("a")]
            public sealed record class A : R
            {
                public int Amount { get; set; }
            }
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Contains("class ROrm", run.Generated);
        Assert.Contains("class AOrm", run.Generated);

        var assembly = run.Load();
        var root = new GeneratedApi(assembly, "R").Descriptor;
        var variant = new GeneratedApi(assembly, "A").Descriptor;

        Assert.Equal(root.Table, variant.Table);
        Assert.Equal("kind", root.DiscriminatorColumn);
        Assert.Equal("a", variant.DiscriminatorValue);
    }
}
