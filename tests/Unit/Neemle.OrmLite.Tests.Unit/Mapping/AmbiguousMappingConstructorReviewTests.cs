// Provenance (§3.3): ORML-122, ORML-125, FULL pass, round 1 (new fresh FULL pass at bb1aeac); reviewer-authored, placed unchanged.
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Mapping;

public sealed class AmbiguousMappingConstructorReviewTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ambiguous_construction_is_a_generator_error(bool embedded)
    {
        const string embeddedSource = """
            public class Address
            {
                public Address(int unused = 0) { }
                public Address(string unused = "") { }
                public string? City { get; set; }
            }

            [Table("review_ambiguous_embedded")]
            public class Customer
            {
                public Guid Id { get; set; }
                [Embedded("home")]
                public Address? Home { get; set; }
            }
            """;

        const string externalSource = """
            public class M
            {
                public M(int unused = 0) { }
                public M(string unused = "") { }
                public Guid Id { get; set; }
            }

            [ExternalMapping(typeof(M), "review_ambiguous_external")]
            [ExternalColumn(nameof(M.Id), "id", Key = true)]
            public static partial class MMap { }
            """;

        var run = MappingGenerator.Run(
            embedded ? embeddedSource : externalSource);

        Assert.Contains(run.Diagnostics,
            d => d.Severity == DiagnosticSeverity.Error);
    }
}
