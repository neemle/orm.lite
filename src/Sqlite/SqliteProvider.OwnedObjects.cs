namespace Neemle.OrmLite.Sqlite;

public sealed partial class SqliteProvider
{
    static SqliteProvider() => OwnedObjects.Register(Instance.Id, SqliteOwnedObjects.Rule);
}
