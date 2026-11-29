// Provenance (§3.3): ORML-125, FULL pass, round 1 (new fresh FULL pass at bb1aeac); reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ExternalMapping;

public sealed class DuplicateExternalColumnReviewTests
{
    [Fact]
    public void Duplicate_database_columns_are_generator_errors()
    {
        var run = MappingGenerator.Run("""
            public class M
            {
                public Guid Id { get; set; }
                public int First { get; set; }
                public int Second { get; set; }
            }

            [ExternalMapping(typeof(M), "review_external_duplicate_column")]
            [ExternalColumn(nameof(M.Id), "id", Key = true)]
            [ExternalColumn(nameof(M.First), "value")]
            [ExternalColumn(nameof(M.Second), "value")]
            public static partial class MMap { }
            """);

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "ORMLITE053" &&
            d.Severity == DiagnosticSeverity.Error);
    }
}
