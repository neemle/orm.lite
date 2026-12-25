using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

public sealed class Screened
{
    public long Id { get; init; }
    public long? ParentId { get; init; }
    public Screened? Parent { get; set; }
}

internal static class ScreenedModel
{
    internal static readonly GraphLimits Limits = new(new(2, 4, 4), new(10, 10, 10));

    static ScreenedModel()
    {
        var descriptor = EntityDescriptor.Of(typeof(Screened).FullName!, "screened", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("ParentId", "parent_id", ColumnType.Int64, true, false);
        OrmMeta.Register<Screened>(descriptor);
        GraphModel.Register(new GraphEntityBinding<Screened>(descriptor, Map,
            new GraphKeyBinding<Screened, long>("id", s => s.Id),
            new GraphReferenceBinding<Screened, Screened, long>("Parent", "parent_id",
                s => new(s.ParentId.HasValue, s.ParentId ?? 0), (s, parent) => s.Parent = parent)));
        RelationPolicies.Register<Screened>(Limits, RelationPolicy<Screened>.For(
            GraphPaths.Edge<Screened, Screened>("Parent"), RelationLoadMode.Eager));
    }

    internal static Query<Screened> Query(OrmContext db) => new(db, Map);

    private static Screened Map(DbDataReader r) => new()
    {
        Id = r.GetInt64(0),
        ParentId = r.IsDBNull(1) ? null : r.GetInt64(1),
    };
}

public abstract class CtePolicySuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private const string Refusal =
        "Graph request refused: UnsupportedShape. A named read (CTE) cannot be read as Screened entities, because a "
        + "relation-loading policy or relation scope does not work inside a named read. Where the named read only "
        + "filters, apply those filters to a query over the entity's own table.";

    private OrmContext Db => database.Context;

    private Cte<Screened> Named() => ScreenedModel.Query(Db).Where(s => s.Id > 1).AsCte("screened_later");

    private static async Task Refused(Func<Task> read)
    {
        var error = await Assert.ThrowsAsync<GraphRequestException>(read);
        Assert.Equal(GraphRequestError.UnsupportedShape, error.Error);
        Assert.Equal(Refusal, error.Message);
    }

    [SkippableFact]
    public async Task Every_row_read_of_a_named_read_is_refused_before_any_statement()
    {
        database.RequireAvailable();
        await database.ExecuteAsync("DROP TABLE IF EXISTS screened");
        var named = Named();
        await using var connection = await Db.DataSource.OpenConnectionAsync();
        var suppressed = new RelationReadOptions(EagerBehavior.Suppress);

        await Assert.ThrowsAnyAsync<DbException>(() => Db.Query(named).CountAsync());
        await Refused(() => Db.Query(named).ToListAsync());
        await Refused(() => Db.Query(named).FirstOrDefaultAsync());
        await Refused(() => Db.Query(named).ToListAsync(new RelationReadOptions()));
        await Refused(() => Db.Query(named).ToListAsync(suppressed));
        await Refused(() => Db.Query(named).FirstOrDefaultAsync(new RelationReadOptions()));
        await Refused(() => Db.Query(named).FirstOrDefaultAsync(connection, suppressed, default));
    }

    [SkippableFact]
    public async Task A_named_read_read_in_a_relation_scope_is_refused_before_any_statement()
    {
        database.RequireAvailable();
        await database.ExecuteAsync("DROP TABLE IF EXISTS screened");
        var named = Named();
        await using var scope = await LoadingScope.OpenAsync(Db,
            new LoadingScopeOptions(ScreenedModel.Limits, 1, TimeSpan.FromMinutes(1)));

        await Refused(() => Db.Query(named).ToListAsync(new RelationReadOptions(Scope: scope)));
        await Refused(() => Db.Query(named).FirstOrDefaultAsync(new RelationReadOptions(Scope: scope)));
    }

    [SkippableFact]
    public async Task WhereIn_over_a_named_read_filters_the_entity_and_applies_the_policy()
    {
        database.RequireAvailable();
        await database.ExecuteAsync("DROP TABLE IF EXISTS screened");
        await database.ExecuteAsync("CREATE TABLE screened (id bigint PRIMARY KEY, parent_id bigint NULL)");
        await database.ExecuteAsync("INSERT INTO screened (id, parent_id) VALUES (1, NULL), (2, 1), (3, 2)");

        var rows = await ScreenedModel.Query(Db).WhereIn(s => s.Id, Named()).OrderBy(s => s.Id).ToListAsync();

        Assert.Equal(new long[] { 2, 3 }, rows.Select(s => s.Id));
        Assert.Equal(new long?[] { 1, 2 }, rows.Select(s => s.Parent?.Id));
    }
}

public sealed class SqliteCtePolicyTests(SqliteDatabase database)
    : CtePolicySuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresCtePolicyTests(PostgresDatabase database)
    : CtePolicySuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;
