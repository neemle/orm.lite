using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Sequences;

internal sealed class SqliteOverDoubles(Support sequence = Support.Emulated) : ISqlProvider
{
    private static readonly ISqlProvider Inner = SqliteProvider.Instance;

    public string Id => Inner.Id;

    public CapabilitySet Capabilities { get; } = CapabilitySet.Declare(Enum.GetValues<Capability>()
        .Select(c => (c, c == Capability.Sequence ? sequence : Inner.Capabilities.Of(c))).ToArray());

    public ISerializer CreateSerializer() => Inner.CreateSerializer();

    public Node Lower(Node tree) => Inner.Lower(tree);

    ISequenceLookup? ISqlProvider.SequenceLookup => Inner.SequenceLookup;
}
