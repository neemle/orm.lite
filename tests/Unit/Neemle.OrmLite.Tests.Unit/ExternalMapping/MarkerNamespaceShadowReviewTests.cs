// Provenance (§3.3): ORML-125, FULL pass, round 2 (fresh FULL pass at a4ce5f6); reviewer-authored, placed unchanged.
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ExternalMapping;

public sealed class MarkerNamespaceShadowReviewTests
{
    [Fact]
    public void A_marker_name_cannot_shadow_generated_repository_references()
    {
        var run = MappingGenerator.Run("""
            public class M
            {
                public Guid Id { get; set; }
            }

            [ExternalMapping(typeof(M), "review_marker_namespace_shadow")]
            [ExternalColumn(nameof(M.Id), "id", Key = true)]
            public static partial class Neemle { }
            """);

        Assert.Empty(run.Diagnostics);
        run.Load();
    }
}
