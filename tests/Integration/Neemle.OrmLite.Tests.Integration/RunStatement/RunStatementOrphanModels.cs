using System.Collections.Generic;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// The smallest owned collection an orphan replacement supports (no row version, no generated key): ORML-290 begins one
// to reach the unit of work that an orphan replacement attaches, which keeps the data source of its context.
[Table("rs_orphan_owners")]
public sealed class RunOrphanOwner
{
    [Key]
    public long Id { get; set; }

    [Reference(nameof(RunOrphanDoc.OwnerId))]
    public List<RunOrphanDoc> Docs { get; set; } = new();
}

[Table("rs_orphan_docs")]
public sealed class RunOrphanDoc
{
    [Key]
    public long Id { get; set; }

    public long OwnerId { get; set; }

    public string Title { get; set; } = "";

    [Reference(nameof(OwnerId))]
    [ForeignKey("fk_rs_orphan_owner", ReferentialAction.Restrict)]
    public RunOrphanOwner? Owner { get; set; }
}
