// Provenance (§3.3): ORML-123, FULL pass, round 1 (new fresh FULL pass at bb1aeac); reviewer-authored, placed unchanged.
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class UnusedFamilyJoinCodecReviewTests
{
    [Fact]
    public void Unsupported_family_joins_generate_no_join_registrations()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("review_unused_family_join", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
            }

            [Variant("a")]
            public sealed class A : R
            {
                public int Amount { get; set; }
            }

            [Variant("b")]
            public sealed class B : R { }
            """);

        Assert.Empty(run.Diagnostics);
        run.Load();

        Assert.DoesNotContain(
            "JoinModel.RegisterColumn", run.Generated);
    }
}
