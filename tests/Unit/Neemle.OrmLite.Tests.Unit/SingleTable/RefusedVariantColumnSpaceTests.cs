using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-516 (Architecture Decision 0e5edb0e v1, D1; §803 FULL R2): a variant the generated code cannot name is left
// out of its family's generated code, but the family's column name space is judged BEFORE that, over every variant
// (D1 keeps the refused variant in the discriminator check on purpose). So ORMLITE025 is the one finding of a refused
// variant only while its columns collide with nothing: a column named like the discriminator, or one property name of
// the family on two columns, adds ORMLITE052. The sets below pin that, so that it cannot move unnoticed.
public sealed class RefusedVariantColumnSpaceTests
{
    private const string Root =
        "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } ";

    private static string[] Ids(string source) =>
        MappingGenerator.Run(source).Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal).ToArray();

    [Fact(DisplayName = "a refused variant's column named like the discriminator is ORMLITE025 and ORMLITE052")]
    public void A_refused_variant_column_can_collide_with_the_discriminator() =>
        Assert.Equal(["ORMLITE025", "ORMLITE052"], Ids(Root + "[Variant(\"a\")] public sealed class A<T> : R "
            + "{ [Column(\"kind\")] public string K { get; set; } = \"\"; }"));

    [Fact(DisplayName = "a refused variant's property on another column than a nameable one's: 025 and 052")]
    public void A_refused_variant_property_can_collide_with_a_nameable_variants()
    {
        Assert.Equal(["ORMLITE025", "ORMLITE052"], Ids(Root + "[Variant(\"a\")] public sealed class A<T> : R "
            + "{ [Column(\"x1\")] public string X { get; set; } = \"\"; } "
            + "[Variant(\"b\")] public sealed class B : R { [Column(\"x2\")] public string X { get; set; } = \"\"; }"));
    }

    [Fact(DisplayName = "a refused variant whose columns collide with nothing is the one ORMLITE025")]
    public void A_refused_variant_without_a_collision_is_one_refusal()
    {
        Assert.Equal(["ORMLITE025"], Ids(Root + "[Variant(\"a\")] public sealed class A<T> : R "
            + "{ [Column(\"x1\")] public string X { get; set; } = \"\"; }"));
    }
}
