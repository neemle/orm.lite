using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

[Table("demo_badges")]
public sealed class DemoBadge
{
    [Key] public Guid Id { get; set; }
    public Guid? HolderId { get; set; }

    [OneToOne(nameof(HolderId), nameof(DemoHolder.Badge))]
    [ForeignKey("fk_demo_badge_holder", ReferentialAction.Restrict)]
    [OneToOneUnique("uq_demo_badge_holder")]
    public DemoHolder? Holder { get; set; }
}
