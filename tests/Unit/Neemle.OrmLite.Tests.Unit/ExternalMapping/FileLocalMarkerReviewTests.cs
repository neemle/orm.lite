// Provenance (§3.3): ORML-125, FULL pass, round 2 (new fresh FULL pass at 551b149); reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ExternalMapping;

public sealed class FileLocalMarkerReviewTests
{
    [Fact]
    public void A_file_local_marker_gets_an_actionable_generator_error()
    {
        var run = MappingGenerator.Run("""
            public class M
            {
                public Guid Id { get; set; }
            }

            [ExternalMapping(typeof(M), "review_file_local_marker")]
            [ExternalColumn(nameof(M.Id), "id", Key = true)]
            file static partial class MMap { }

            public static class Probe
            {
                public static string TableName() => MMap.Table;
            }
            """);

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "ORMLITE053" &&
            d.Severity == DiagnosticSeverity.Error);
    }
}
