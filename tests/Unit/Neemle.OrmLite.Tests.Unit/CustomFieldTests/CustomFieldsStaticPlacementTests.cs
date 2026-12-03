using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>§803 reviewer test (ORML-310, FULL, round 1): a static get-only CustomFields property is ORMLITE058, not a generator crash (F310-2).</summary>
public sealed class CustomFieldsStaticPlacementTests
{
    [Fact]
    public void A_static_get_only_bag_gets_a_placement_diagnostic()
    {
        var result = Generate.Run("""
            [Table("docs")]
            public sealed class Doc
            {
                [Key] public Guid Id { get; set; }
                public static CustomFields Shared { get; } = new();
            }
            """);

        var refusal = Assert.Single(
            result.Diagnostics, d => d.Id == "ORMLITE058");

        Assert.Contains("Doc.Shared", refusal.GetMessage());
        Assert.Empty(result.CompileErrors);
    }
}
