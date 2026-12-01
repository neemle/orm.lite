// Provenance (§3.3): ORML-125, FULL pass, round 1 (fresh FULL pass at ccc1cad); reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ExternalMapping;

public sealed class ClassAttributeConflictReviewTests
{
    [Fact]
    public void Class_index_conflicts_with_external_mapping()
    {
        var run = MappingGenerator.Run("""
            [Index(nameof(Name), Unique = true)]
            public class M
            {
                public Guid Id { get; set; }
                public string Name { get; set; } = "";
            }

            [ExternalMapping(typeof(M), "review_external_class_attribute")]
            [ExternalColumn(nameof(M.Id), "id", Key = true)]
            [ExternalColumn(nameof(M.Name), "name")]
            public static partial class MMap { }
            """);

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "ORMLITE053" &&
            d.Severity == DiagnosticSeverity.Error);
    }
}
