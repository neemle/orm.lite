// Provenance (§3.3): ORML-125, FULL pass, round 1 (new fresh FULL pass at bb1aeac); reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ExternalMapping;

public sealed class MarkerMemberNameCollisionReviewTests
{
    [Theory]
    [InlineData("Map")]
    [InlineData("Query")]
    [InlineData("Table")]
    public void Marker_member_name_collisions_are_diagnosed(string marker)
    {
        var run = MappingGenerator.Run($$"""
            public class M
            {
                public Guid Id { get; set; }
            }

            [ExternalMapping(typeof(M), "review_marker_member_collision")]
            [ExternalColumn(nameof(M.Id), "id", Key = true)]
            public static partial class {{marker}} { }
            """);

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "ORMLITE053" &&
            d.Severity == DiagnosticSeverity.Error);

        Assert.DoesNotContain(run.Output.GetDiagnostics(),
            d => d.Id == "CS0542");
    }
}
