// Provenance (§3.3): ORML-123, FULL pass, round 1 (fresh FULL pass at ccc1cad); reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class ExcludedOverrideReviewTests
{
    [Fact]
    public void Variant_cannot_remove_a_root_column_with_NotAColumn()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("review_excluded_override", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }

                [Column("body")]
                public abstract string Text { get; set; }
            }

            [Variant("a")]
            public sealed class A : R
            {
                [NotAColumn]
                public override string Text { get; set; } = "";
            }
            """);

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "ORMLITE055" &&
            d.Severity == DiagnosticSeverity.Error);
    }
}
