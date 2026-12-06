using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteSerializer : IOwnedNameSource
{
    Func<Node, (string Kind, string Name)?> IOwnedNameSource.OwnedNameRule => SqliteOwnedObjects.Rule;
}
