namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresProvider
{
    static PostgresProvider() => OwnedObjects.Register(Instance.Id, PostgresOwnedObjects.Rule);
}
