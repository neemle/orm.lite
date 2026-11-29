// §803 FULL proposal (ORML-119/120/121/127, FULL, round 1); placed unchanged except mechanical fixes for QA execution.
using Neemle.OrmLite;

namespace Neemle.OrmLite.Tests.Integration.Model;

[Table("it_reused_identity_docs")]
public sealed class ReusedIdentityDoc
{
    [Key, DatabaseGenerated]
    public long Id { get; set; }

    [Version]
    public long Version { get; set; }

    public string Title { get; set; } = "";
}
