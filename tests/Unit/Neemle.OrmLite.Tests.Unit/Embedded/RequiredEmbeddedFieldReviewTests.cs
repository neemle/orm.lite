// Provenance (§3.3): ORML-122, FULL pass, round 2; reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Embedded;

public sealed class RequiredEmbeddedFieldReviewTests
{
    [Fact]
    public void Unpopulated_required_embedded_members_are_diagnosed()
    {
        var run = MappingGenerator.Run("""
            public class Address
            {
                public required int Token;
                public string City { get; set; } = "";
            }

            [Table("review_required_embedded")]
            public class Customer
            {
                public Guid Id { get; set; }

                [Embedded("home")]
                public Address? Home { get; set; }
            }
            """);

        Assert.Contains(run.Diagnostics,
            d => d.Id == "ORMLITE050"
                && d.Severity == DiagnosticSeverity.Error);
    }
}
