using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed record Unscreened(long Id);

internal static class UnscreenedModel
{
    static UnscreenedModel()
    {
        var descriptor = EntityDescriptor.Of(typeof(Unscreened).FullName!, "unscreened", true)
            .Property("Id", "id", ColumnType.Int64, false, true);
        OrmMeta.Register<Unscreened>(descriptor);
        GraphModel.Register(new GraphEntityBinding<Unscreened>(descriptor, Map,
            new GraphKeyBinding<Unscreened, long>("id", u => u.Id)));
    }

    internal static Query<Unscreened> Query(OrmContext db) => new(db, Map);

    private static Unscreened Map(DbDataReader r) => new(r.GetInt64(0));
}

public abstract class CtePolicyEdgeSuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private const string Refusal =
        "Graph request refused: UnsupportedShape. A named read (CTE) cannot be read as Unscreened entities, because a "
        + "relation-loading policy or relation scope does not work inside a named read. Where the named read only "
        + "filters, apply those filters to a query over the entity's own table.";

    private OrmContext Db => database.Context;

    private static async Task Refused(Func<Task> read)
    {
        var error = await Assert.ThrowsAsync<GraphRequestException>(read);
        Assert.Equal(GraphRequestError.UnsupportedShape, error.Error);
        Assert.Equal(Refusal, error.Message);
    }

    [SkippableFact]
    public async Task Where_over_the_entity_s_own_table_filters_and_applies_the_policy()
    {
        database.RequireAvailable();
        await database.ExecuteAsync("DROP TABLE IF EXISTS screened");
        await database.ExecuteAsync("CREATE TABLE screened (id bigint PRIMARY KEY, parent_id bigint NULL)");
        await database.ExecuteAsync("INSERT INTO screened (id, parent_id) VALUES (1, NULL), (2, 1), (3, 2)");

        var rows = await ScreenedModel.Query(Db).Where(s => s.Id > 1).OrderBy(s => s.Id).ToListAsync();

        Assert.Equal(new long[] { 2, 3 }, rows.Select(s => s.Id));
        Assert.Equal(new long?[] { 1, 2 }, rows.Select(s => s.Parent?.Id));
    }

    [SkippableFact]
    public async Task A_relation_scope_alone_refuses_a_named_read_before_any_statement()
    {
        database.RequireAvailable();
        await database.ExecuteAsync("DROP TABLE IF EXISTS unscreened");
        var named = UnscreenedModel.Query(Db).Where(u => u.Id > 1).AsCte("unscreened_later");
        await using var scope = await LoadingScope.OpenAsync(Db,
            new LoadingScopeOptions(ScreenedModel.Limits, 1, TimeSpan.FromMinutes(1)));

        await Refused(() => Db.Query(named).ToListAsync(new RelationReadOptions(Scope: scope)));
        await Refused(() => Db.Query(named).FirstOrDefaultAsync(new RelationReadOptions(Scope: scope)));

        await database.ExecuteAsync("CREATE TABLE unscreened (id bigint PRIMARY KEY)");
        await database.ExecuteAsync("INSERT INTO unscreened (id) VALUES (1), (2)");

        Assert.Equal([new Unscreened(2)], await Db.Query(named).ToListAsync(new RelationReadOptions()));
    }
}

public sealed class SqliteCtePolicyEdgeTests(SqliteDatabase database)
    : CtePolicyEdgeSuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresCtePolicyEdgeTests(PostgresDatabase database)
    : CtePolicyEdgeSuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;
