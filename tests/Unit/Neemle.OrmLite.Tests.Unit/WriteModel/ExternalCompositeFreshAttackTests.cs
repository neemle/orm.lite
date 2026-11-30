// §803 FULL proposal (ORML-119/120/121/127, FULL pass 2, round 1); placed unchanged except mechanical fixes for QA execution.
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

public sealed class ExternalCompositeFreshAttackTests
{
    [Fact]
    public void External_composite_endpoint_must_be_refused()
    {
        var library = Generate.Library("""
            [Table("review_external_pairs")]
            public class Pair
            {
                [Key(Order = 1)]
                public Guid TenantId { get; set; }

                [Key(Order = 2)]
                public Guid Id { get; set; }

                public string Note { get; set; } = "";
            }
            """);

        var result = Generate.Run("""
            [Table("review_external_owners")]
            public class Owner
            {
                [Key]
                public Guid Id { get; set; }

                [ManyToMany(
                    "review_external_owner_pairs",
                    "owner_id",
                    "pair_id")]
                public System.Collections.Generic.List<Library.Pair> Pairs
                    { get; set; } = new();
            }
            """, library);

        Assert.Contains(result.Diagnostics, d => d.Id == "ORMLITE026");
        Assert.DoesNotContain("LoadPairsAsync", result.Text);
    }
}
