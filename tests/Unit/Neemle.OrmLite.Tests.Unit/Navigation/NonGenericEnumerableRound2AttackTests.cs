// Provenance (§3.3): ORML-178, FULL, round 2; reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Navigation;

public sealed class NonGenericEnumerableRound2AttackTests
{
    [Theory]
    [InlineData("System.Collections.ArrayList")]
    [InlineData("System.Collections.IEnumerable")]
    [InlineData("System.Collections.ICollection")]
    public void A_non_generic_enumerable_is_refused_without_a_missing_repository(
        string propertyType)
    {
        var result = Generate.Run($$"""
            [Table("attack_owners")]
            public class Owner
            {
                public Guid Id { get; set; }

                [Reference("Id")]
                public {{propertyType}} Items { get; set; } = null!;
            }
            """);

        Assert.Empty(result.CompileErrors);
        Assert.Contains("'Owner.Items'",
            result.Single("ORMLITE023").GetMessage());
        Assert.DoesNotContain("LoadItemsAsync", result.Text);
    }
}
