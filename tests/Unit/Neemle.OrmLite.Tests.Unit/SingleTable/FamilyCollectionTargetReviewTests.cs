// Provenance (§3.3): ORML-123, FULL pass, round 2; reviewer-authored, placed unchanged.
// HELD (§803.8): finding R2-4 is routed to ORML-178, which owes a collection of single-table family members. The only
// edits are this header, the Skip constant and its use; the test is allow-listed in tests/unit-allowlist.txt.
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class FamilyCollectionTargetReviewTests
{
    private const string Held = "HELD (§803.8): ORML-178 owes a collection whose element type is a single-table family "
        + "member (§803 ORML-123 FULL round 2, finding R2-4).";

    [Fact(Skip = Held)]
    public void A_collection_can_contain_family_members()
    {
        var run = MappingGenerator.Run("""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [Table("review_family_parents")]
            public class Parent
            {
                public Guid Id { get; set; }
                public List<R> Children { get; set; } = [];
            }

            [SingleTable("review_family_children", "kind")]
            public abstract class R
            {
                public Guid Id { get; set; }
                public Guid ParentId { get; set; }
            }

            [Variant("a")] public sealed class A : R { }

            public static class Probe
            {
                public static async Task Load(OrmContext db, Parent parent)
                {
                    await ParentOrm.LoadChildrenAsync(db, parent);
                }
            }
            """);

        Assert.Empty(run.Diagnostics);
        run.Load();
        Assert.Contains("LoadChildrenAsync", run.Generated);
    }
}
