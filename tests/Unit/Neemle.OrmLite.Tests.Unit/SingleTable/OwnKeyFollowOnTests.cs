using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-518 (Architecture Decision 0e5edb0e v1, D3): a variant's own key is refused by ONE ORMLITE055 that names the cause
// and the remedy. Before, the root's union copy of the key property and the variant's own entity added ORMLITE022 (the
// part is nullable), 040, 041 and 052 findings that name no cause and read as independent defects. After ORMLITE055
// has judged, a variant's own properties lose their key marks in both places. An override of a root member that is no column
// keeps its extra finding: that one names a different true cause. Every row asserts the COMPLETE id set of its source.
public sealed class OwnKeyFollowOnTests
{
    private const string Root = "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } ";

    private const string Keyless =
        "[SingleTable(\"f\", \"kind\")] public abstract class R { public string Name { get; set; } = \"\"; } ";

    private static string Ids(string source) =>
        string.Join(",", MappingGenerator.Run(source).Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal));

    [Theory(DisplayName = "a variant's own key, in whatever shape, is exactly one ORMLITE055")]
    [InlineData(Root + "[Variant(\"a\")] public sealed class A : R { [Key] public long Num { get; set; } }")]
    [InlineData(Root + "[Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public long Num { get; set; } }")]
    [InlineData(Root + "[Variant(\"a\")] public sealed class A : R { [Key(Order = 2)] public int Part { get; set; } }")]
    [InlineData(Keyless + "[Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public long Serial { get; set; } }")]
    [InlineData(Keyless + "[Variant(\"a\")] public sealed class A : R { public long Id { get; set; } }")]
    public void An_own_key_is_one_refusal(string source) => Assert.Equal("ORMLITE055", Ids(source));

    [Fact(DisplayName = "a root with a generated key and a variant with an own generated key is one ORMLITE055")]
    public void An_own_generated_key_beside_a_generated_root_key_is_one_refusal()
    {
        Assert.Equal("ORMLITE055", Ids("[SingleTable(\"f\", \"kind\")] public abstract class R { [Key, DatabaseGenerated] public long Id { get; set; } } "
            + "[Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public long Num { get; set; } }"));
    }

    [Fact(DisplayName = "a variant with an own key and another with a plain column is one ORMLITE055, for the first only")]
    public void The_refusal_is_the_own_key_variant_only()
    {
        var run = MappingGenerator.Run(Root + "[Variant(\"a\")] public sealed class A : R { [Key] public long Num { get; set; } } "
            + "[Variant(\"b\")] public sealed class B : R { public string Text { get; set; } = \"\"; }");

        var error = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE055", error.Id);
        Assert.Contains("'A' is part of a single-table family and has a key of its own, 'Num'", error.GetMessage());
    }

    [Theory(DisplayName = "an override of a root member that is no column keeps the extra finding that names its own cause")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [NotAColumn] public virtual long Seq { get; set; } } [Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public override long Seq { get; set; } }", "ORMLITE041,ORMLITE055")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [NotAColumn] public virtual long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { [Version] public override long Rev { get; set; } }", "ORMLITE042,ORMLITE055")]
    public void An_override_keeps_its_extra_finding(string source, string expected) => Assert.Equal(expected, Ids(source));
}
