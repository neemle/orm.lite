// §803 FULL proposal (ORML-119/120/121/127, FULL pass 2, round 1); placed unchanged except mechanical fixes for QA execution.
using System.Collections.Generic;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Model;

[Table("review_orphan_owners")]
public sealed class ReviewOrphanOwner
{
    [Key]
    public long Id { get; set; }

    [Reference(nameof(ReviewOrphanDoc.OwnerId))]
    public List<ReviewOrphanDoc> Docs { get; set; } = new();
}

[Table("review_orphan_docs")]
public sealed class ReviewOrphanDoc
{
    [Key]
    public long Id { get; set; }

    public long OwnerId { get; set; }

    [Version]
    public long Version { get; set; }

    public string Title { get; set; } = "";

    [Reference(nameof(OwnerId))]
    [ForeignKey("fk_review_orphan_owner", ReferentialAction.Restrict)]
    public ReviewOrphanOwner? Owner { get; set; }
}
