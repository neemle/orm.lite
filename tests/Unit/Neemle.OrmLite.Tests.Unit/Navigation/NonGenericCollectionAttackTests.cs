// Provenance (§3.3): ORML-178, FULL, round 1; reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Navigation;

public sealed class NonGenericCollectionAttackTests
{
    [Fact]
    public void A_non_generic_subclass_of_List_is_refused_as_a_collection()
    {
        var result = Generate.Run("""
            public class IntItems
                : System.Collections.Generic.List<int>
            {
            }

            [Table("attack_owners")]
            public class Owner
            {
                public Guid Id { get; set; }

                [Reference("Id")]
                public IntItems Items { get; set; } = new();
            }
            """);

        Assert.Empty(result.CompileErrors);
        Assert.Contains("'Owner.Items'",
            result.Single("ORMLITE023").GetMessage());
        Assert.DoesNotContain("LoadItemsAsync", result.Text);
        Assert.DoesNotContain("IntItemsOrm", result.Text);
    }
}
