// Provenance (§3.3): ORML-125, FULL pass, round 2; reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ExternalMapping;

public sealed class ConflictingPropertyAttributeReviewTests
{
    [Fact]
    public void External_mapping_rejects_property_mapping_attributes()
    {
        var run = MappingGenerator.Run("""
            public class M
            {
                public Guid Id { get; set; }

                [NotAColumn]
                public string Name { get; set; } = "";
            }

            [ExternalMapping(typeof(M), "review_external_conflict")]
            [ExternalColumn(nameof(M.Id), "id", Key = true)]
            [ExternalColumn(nameof(M.Name), "name")]
            public static partial class MMap { }

            public static class Probe
            {
                public static object?[] Values() =>
                    MMap.Values(new M { Id = Guid.Empty, Name = "lost" });
            }
            """);

        Assert.Contains(run.Diagnostics,
            d => d.Id == "ORMLITE053"
                && d.Severity == DiagnosticSeverity.Error);
    }
}
