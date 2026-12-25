using Neemle.OrmLite.Tests.GraphSaving;

namespace Neemle.OrmLite.Tests.Integration.GraphSaving;

internal sealed class SaveLateProjection
{
    public Guid Id { get; set; }
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "";
}
