using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-516 (Architecture Decision 0e5edb0e v1, D1): a [Variant] the generated code cannot name (generic, nested in a
// generic type, file-local, private or protected) is refused by the ORMLITE025 every other entity gets, and it is left out
// of its family's generated Value and Map. Before, a generic variant reached the composer by its open name and the generator
// ended in ORMLITE031 (GEN003 "Invalid identifier"). Every test asserts the COMPLETE diagnostic id set of its source.
public sealed class UnnameableVariantTests
{
    private const string Root = "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } ";

    private static string[] Ids(string source) =>
        MappingGenerator.Run(source).Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal).ToArray();

    [Theory(DisplayName = "a variant the generated code cannot name is exactly one ORMLITE025")]
    [InlineData("[Variant(\"a\")] public sealed class A<T> : R { }")]
    [InlineData("public class Outer<T> { [Variant(\"a\")] public sealed class A : R { } }")]
    [InlineData("[Variant(\"a\")] file sealed class A : R { }")]
    [InlineData("public class Outer { [Variant(\"a\")] private sealed class A : R { } }")]
    [InlineData("public class Outer { [Variant(\"a\")] protected sealed class A : R { } }")]
    [InlineData("[Variant(\"a\")] public sealed class A<T> : R { public string Own { get; set; } = \"\"; }")]
    [InlineData("[Variant(\"a\")] file sealed class A : R { public string Own { get; set; } = \"\"; }")]
    public void An_unnameable_variant_is_one_refusal(string variant) => Assert.Equal(["ORMLITE025"], Ids(Root + variant));

    [Fact(DisplayName = "the ORMLITE025 of a generic variant is an error at the variant and names the variant and the cause")]
    public void The_refusal_names_the_variant()
    {
        var run = MappingGenerator.Run(Root + "[Variant(\"a\")] public sealed class Gen<T> : R { }");

        var error = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE025", error.Id);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("Entity 'Gen' cannot be named by the generated code", error.GetMessage());
        Assert.Contains("generic type", error.GetMessage());
        Assert.Equal("Gen", error.Location.SourceTree!.ToString().Substring(error.Location.SourceSpan.Start, error.Location.SourceSpan.Length));
    }

    [Fact(DisplayName = "a family keeps its nameable variants beside a refused one: the root dispatches to them and not to the refused one")]
    public void The_family_dispatches_to_the_nameable_variants_only()
    {
        var run = MappingGenerator.Run(Root + "[Variant(\"a\")] public sealed class A : R { } "
            + "[Variant(\"g\")] public sealed class G<T> : R { } [Variant(\"b\")] public sealed class B : R { }");

        Assert.Equal(["ORMLITE025"], run.Diagnostics.Select(d => d.Id).ToArray());
        Assert.Contains("\"a\" => AOrm.Map(r)", run.Generated);
        Assert.Contains("\"b\" => BOrm.Map(r)", run.Generated);
        Assert.DoesNotContain("GOrm", run.Generated);
        Assert.DoesNotContain("\"g\"", run.Generated);
        Assert.Contains("A => \"a\"", run.Generated);
        Assert.Contains("B => \"b\"", run.Generated);
    }

    [Fact(DisplayName = "a refused variant still takes part in the family's discriminator check: its value shared with another variant is ORMLITE052")]
    public void A_refused_variant_still_counts_for_the_discriminator_value()
    {
        Assert.Equal(["ORMLITE025", "ORMLITE052"],
            Ids(Root + "[Variant(\"a\")] public sealed class A<T> : R { } [Variant(\"a\")] public sealed class B : R { }"));
    }

    [Fact(DisplayName = "a generic root is refused by ORMLITE025 and no variant of it crashes the generator")]
    public void A_generic_root_is_one_refusal()
    {
        Assert.Equal(["ORMLITE025"], Ids("[SingleTable(\"f\", \"kind\")] public abstract class G<T> { public Guid Id { get; set; } } "
            + "[Variant(\"a\")] public sealed class A : G<int> { }"));
    }
}
