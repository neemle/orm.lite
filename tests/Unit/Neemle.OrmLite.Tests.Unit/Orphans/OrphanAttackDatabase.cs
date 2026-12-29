using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Orphans;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Orphans;

internal sealed class OrphanAttackDatabase : IAsyncDisposable
{
    private readonly StatementDatabase _database = new();

    internal OrmContext Context { get; private set; } = null!;
    internal List<StatementSeen> Statements => _database.Commands;

    internal static Task<OrphanAttackDatabase> OpenAsync(string provider)
    {
        ReplaceModel.Register();
        var db = new OrphanAttackDatabase();
        db.Context = db._database.Context(provider == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance);
        return Task.FromResult(db);
    }

    public ValueTask DisposeAsync() => Context.DisposeAsync();
}
