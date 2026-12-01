// Provenance (§3.3): ORML-178, FULL, round 1; reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Navigation;

public sealed class CollectionIdentityAttackTests
{
    [Theory]
    [InlineData("List")]
    [InlineData("IList")]
    [InlineData("IReadOnlyList")]
    public void A_user_collection_cannot_impersonate_a_supported_framework_type(
        string name)
    {
        var result = Generate.Run($$"""
            public class {{name}}<T>
                : System.Collections.Generic.List<T>
            {
            }

            [Table("attack_owners")]
            public class Owner
            {
                public Guid Id { get; set; }

                [Reference("OwnerId")]
                public {{name}}<Child> Items { get; set; } = new();
            }

            [Table("attack_children")]
            public class Child
            {
                public Guid Id { get; set; }
                public Guid OwnerId { get; set; }
            }
            """);

        Assert.Empty(result.CompileErrors);
        Assert.Contains("'Owner.Items'",
            result.Single("ORMLITE023").GetMessage());
        Assert.DoesNotContain("LoadItemsAsync", result.Text);
    }
}
