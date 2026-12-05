using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-297 (ORML-474, leaf A): a single-table family's write marks belong to the root. A variant's own [Version] and its
// own generated key are refused with ONE ORMLITE055 each, a variant's own non-key [DatabaseGenerated] stays ONE ORMLITE041,
// and no refused mark leaves a second finding on the root's union copy or on the variant's own entity (Architecture
// Decision 9322e1d4 v1, D1 and D2). Every test asserts the COMPLETE diagnostic id set of its source.
public sealed class SingleTableWriteMarkRefusalTests
{
    private const string Root = "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } ";

    private static string[] Ids(string source) =>
        MappingGenerator.Run(source).Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal).ToArray();

    [Fact(DisplayName = "a variant's own [Version] is exactly one ORMLITE055 at the variant, naming the member and the root as the place for it")]
    public void An_own_version_is_one_family_refusal()
    {
        var run = MappingGenerator.Run(Root + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } }");

        var error = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE055", error.Id);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("'A' is part of a single-table family and declares the [Version] 'Rev' of its own", error.GetMessage());
        Assert.Contains("declare [Version] on the root 'R'", error.GetMessage());
        Assert.DoesNotContain("on the root, which", error.GetMessage());
        Assert.Equal("A", error.Location.SourceTree!.ToString().Substring(error.Location.SourceSpan.Start, error.Location.SourceSpan.Length));
    }

    [Fact(DisplayName = "a variant's own non-key [DatabaseGenerated] stays exactly one ORMLITE041 and no ORMLITE055")]
    public void An_own_generated_non_key_is_one_generic_refusal()
    {
        var run = MappingGenerator.Run(Root + "[Variant(\"a\")] public sealed class A : R { [DatabaseGenerated] public long Seq { get; set; } }");

        var error = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE041", error.Id);
        Assert.Contains("'A'", error.GetMessage());
        Assert.Contains("the one and only key", error.GetMessage());
    }

    [Fact(DisplayName = "the exact id set of a variant's own [Version] and of its own non-key [DatabaseGenerated]")]
    public void Own_version_and_own_generated_non_key_id_sets()
    {
        Assert.Equal(["ORMLITE055"], Ids(Root + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } }"));
        Assert.Equal(["ORMLITE041"], Ids(Root + "[Variant(\"a\")] public sealed class A : R { [DatabaseGenerated] public long Seq { get; set; } }"));
    }

    [Fact(DisplayName = "a variant's own [Key, DatabaseGenerated] is one ORMLITE055 that names the generated key and the root as its owner")]
    public void An_own_generated_key_names_the_root()
    {
        var run = MappingGenerator.Run(Root + "[Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public long Num { get; set; } }");

        var error = Assert.Single(run.Diagnostics, d => d.Id == "ORMLITE055");
        Assert.Contains("'A' is part of a single-table family and has a key of its own, 'Num'", error.GetMessage());
        Assert.Contains("marked [DatabaseGenerated]", error.GetMessage());
        Assert.Contains("declare [Key, DatabaseGenerated] on the root 'R', or drop both", error.GetMessage());
        Assert.DoesNotContain("on the root, which", error.GetMessage());
        Assert.DoesNotContain(run.Diagnostics, d => d.Id is "ORMLITE041" or "ORMLITE042");
    }

    [Fact(DisplayName = "the exact id set of a variant's own [Key, DatabaseGenerated]: no finding besides the refusal")]
    public void An_own_generated_key_id_set()
    {
        Assert.Equal(["ORMLITE055"], Ids(Root + "[Variant(\"a\")] public sealed class A : R { "
            + "[Key, DatabaseGenerated] public long Num { get; set; } }"));
    }

    [Fact(DisplayName = "on a root that has no key of its own, a variant's own [Key, DatabaseGenerated] is the only finding (the consumer-build fixture)")]
    public void An_own_generated_key_on_a_keyless_root_is_the_only_finding()
    {
        Assert.Equal(["ORMLITE055"], Ids("[SingleTable(\"f\", \"kind\")] public abstract class R { public string Name { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public long Serial { get; set; } }"));
    }

    [Fact(DisplayName = "a variant's own plain [Key] id set is the baseline the generated key adds nothing to")]
    public void An_own_plain_key_id_set()
    {
        Assert.Equal(["ORMLITE055"],
            Ids(Root + "[Variant(\"a\")] public sealed class A : R { [Key] public long Num { get; set; } }"));
    }

    [Fact(DisplayName = "the root's own [Version] and generated key build clean: the refusals are the variant's alone")]
    public void The_root_may_own_the_marks()
    {
        Assert.Empty(Ids("[SingleTable(\"f\", \"kind\")] public abstract class R { [Key, DatabaseGenerated] public long Id { get; set; } [Version] public long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public string Text { get; set; } = \"\"; }"));
    }

    [Fact(DisplayName = "a variant's own [Version] beside the root's says to remove it, not to declare a second on the root")]
    public void An_own_version_beside_the_roots_says_to_remove_it()
    {
        var run = MappingGenerator.Run("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Version] public long Rev { get; set; } } "
            + "[Variant(\"a\")] public sealed class A : R { [Version] public long Other { get; set; } }");

        var error = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE055", error.Id);
        Assert.Contains("declares the [Version] 'Other' of its own", error.GetMessage());
        Assert.Contains("the root 'R' already has its [Version] 'Rev'", error.GetMessage());
        Assert.Contains("remove [Version] from the variant", error.GetMessage());
        Assert.DoesNotContain("declare [Version] on the root", error.GetMessage());
        Assert.DoesNotContain("on the root, which", error.GetMessage());
    }

    [Fact(DisplayName = "a variant's own [Version] on a root without one still says to declare it on the root")]
    public void An_own_version_on_an_unversioned_root_says_to_declare_it_on_the_root()
    {
        var error = Assert.Single(MappingGenerator.Run(Root + "[Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } }").Diagnostics);

        Assert.Contains("declare [Version] on the root 'R'", error.GetMessage());
        Assert.DoesNotContain("already has", error.GetMessage());
    }

    // docs/generator-diagnostics.md says which of these shapes add a finding besides the ORMLITE055 (ORML-297 review L2): the
    // sets below are what the generator reports today. ORML-518 (Architecture Decision 0e5edb0e v1, D3) changed the
    // three own-key rows of this file from ORMLITE022,ORMLITE022,ORMLITE055 (the generated key beside the root's:
    // also 041 twice) to ORMLITE055: a variant's own key marks are stripped after the refusal; the two override rows
    // below stay as they were.
    [Theory(DisplayName = "the exact id sets of the shapes where a refused write mark is not the only finding")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { "
        + "[Key, DatabaseGenerated] public long Id { get; set; } } [Variant(\"a\")] public sealed class A : R { "
        + "[Key, DatabaseGenerated] public long Num { get; set; } }", "ORMLITE055")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [NotAColumn] public virtual long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { [Version] public override long Rev { get; set; } }", "ORMLITE042,ORMLITE055")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [NotAColumn] public virtual long Seq { get; set; } } [Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public override long Seq { get; set; } }", "ORMLITE041,ORMLITE055")]
    public void Some_refused_shapes_add_findings_of_their_own(string source, string expected) =>
        Assert.Equal(expected, string.Join(",", Ids(source)));
}
