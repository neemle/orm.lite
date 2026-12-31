using Neemle.OrmLite;

namespace OrmLiteDemo;

[Table("demo_holders")]
public sealed class DemoHolder
{
    [Key] public Guid Id { get; set; }

    [InverseOneToOne(nameof(DemoBadge.Holder))]
    public DemoBadge? Badge { get; set; }
}
