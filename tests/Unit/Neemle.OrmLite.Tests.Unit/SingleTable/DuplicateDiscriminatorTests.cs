using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// A discriminator value declared on two variants is refused with ORMLITE052 alone: the generator still produces code that
// compiles (the root Map dispatches each value once), so the build reports the family's error and not a generator failure
// (ORMLITE031) or a compile error in the generated code.
public sealed class DuplicateDiscriminatorTests
{
    [Fact]
    public void A_value_on_two_variants_is_refused_without_a_generator_failure()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("shapes", "kind")]
            public abstract class Shape { public Guid Id { get; set; } }

            [Variant("round")] public sealed class Circle : Shape { }

            [Variant("round")] public sealed class Disc : Shape { }
            """);

        var only = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE052", only.Id);
        Assert.Contains("declares the discriminator value 'round' on more than one [Variant] (Circle, Disc)", only.GetMessage());
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }
}
