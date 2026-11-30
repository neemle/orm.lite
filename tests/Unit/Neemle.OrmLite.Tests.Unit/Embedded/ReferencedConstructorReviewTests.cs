// Provenance (§3.3): ORML-122, FULL pass, round 1 (fresh FULL pass at ccc1cad); reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Embedded;

public sealed class ReferencedConstructorReviewTests
{
    [Fact]
    public void Embedded_constructor_must_be_accessible_from_consumer()
    {
        var run = MappingGenerator.Run(
            """
            [Table("review_embedded_constructor")]
            public class Customer
            {
                public Guid Id { get; set; }

                [Embedded("home")]
                public Library.Address? Home { get; set; }
            }
            """,
            """
            public class Address
            {
                protected internal Address() { }

                public string City { get; set; } = "";
            }
            """);

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "ORMLITE050" &&
            d.Severity == DiagnosticSeverity.Error);
    }
}
