using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresSerializer : IOwnedNameSource
{
    Func<Node, (string Kind, string Name)?> IOwnedNameSource.OwnedNameRule => PostgresOwnedObjects.Rule;
}
