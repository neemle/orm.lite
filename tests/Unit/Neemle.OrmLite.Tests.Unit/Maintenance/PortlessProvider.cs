using System.Collections;
using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// A provider that knows nothing of maintenance.
internal sealed class PortlessProvider : ISqlProvider
{
    public string Id => "portless";

    public CapabilitySet Capabilities { get; } = TestCapabilities.All(Support.Native);

    public ISerializer CreateSerializer() => throw new NotSupportedException("the portless provider renders nothing.");
}
