// Provenance (§3.3): ORML-122, FULL pass, round 2 (fresh FULL pass at a4ce5f6); reviewer-authored, placed unchanged.
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Embedded;

public sealed class AccessibleConstructorOverloadReviewTests
{
    [Fact]
    public void An_inaccessible_overload_does_not_hide_an_accessible_one()
    {
        var run = MappingGenerator.Run(
            """
            [Table("review_embedded_constructor_overload")]
            public class Customer
            {
                public Guid Id { get; set; }

                [Embedded("home")]
                public Library.Address? Home { get; set; }
            }

            public static class ConstructorProbe
            {
                public static Library.Address Create()
                    => new Library.Address();
            }
            """,
            """
            public class Address
            {
                protected internal Address() { }

                public Address(int unused = 0) { }

                public string City { get; set; } = "";
            }
            """);

        Assert.Empty(run.Output.GetDiagnostics().Where(d =>
            d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(run.Diagnostics);
    }
}
