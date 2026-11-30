using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// A document row an order term reads through a correlated scalar subquery (OrderByJsonKeyOf).
public sealed record OrderDoc(long Id, Jsonb? Payload);

// ORML-301 on a real database: a query whose ordering was replaced no longer reads the table its old order term read, so
// the query can be named like that table and is read as a common table expression; before the fix the name was refused
// as hiding a table the statement no longer reads. A name the statement still reads is still refused.
public abstract class OrderReadsFootprintSuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private static readonly long[] Every = [1, 2, 3, 4, 5, 6, 10, 11, 20, 21];

    private OrmContext Db => database.Context;

    private Query<Branch> ByLeaves() => QueryModel.Branches(Db)
        .OrderByPredicate(b => Neemle.OrmLite.Db.Exists<Leaf>(l => l.BranchId == b.Id));

    [SkippableFact]
    public async Task A_replaced_order_read_leaves_the_table_name_free_for_the_query_to_be_named()
    {
        database.RequireAvailable();
        var cte = ByLeaves().OrderBy(b => b.Id).AsCte("leaves");

        var rows = await Db.Query(cte).OrderBy(b => b.Id).ToListAsync();

        Assert.Equal(Every, rows.Select(b => b.Id).ToArray());
    }

    [SkippableFact]
    public async Task An_order_read_that_is_still_in_the_query_keeps_the_table_name_refused()
    {
        database.RequireAvailable();

        var error = Assert.Throws<ArgumentException>(() => ByLeaves().ThenBy(b => b.Id).AsCte("leaves"));

        Assert.Contains("would hide the table it reads", error.Message, StringComparison.Ordinal);
        Assert.Equal(Every, (await ByLeaves().ThenBy(b => b.Id).OrderBy(b => b.Id).ToListAsync())
            .Select(b => b.Id).ToArray());
    }

    [SkippableFact]
    public async Task A_term_added_with_ThenByPredicate_keeps_its_read_until_the_ordering_is_replaced()
    {
        database.RequireAvailable();
        var query = QueryModel.Branches(Db).OrderBy(b => b.Id)
            .ThenByPredicate(b => Neemle.OrmLite.Db.Exists<Leaf>(l => l.BranchId == b.Id));

        Assert.Throws<ArgumentException>(() => query.AsCte("leaves"));
        var cte = query.OrderBy(b => b.Rank).AsCte("leaves");

        Assert.Equal(Every, (await Db.Query(cte).OrderBy(b => b.Id).ToListAsync()).Select(b => b.Id).ToArray());
    }

    [SkippableFact]
    public async Task A_read_that_another_clause_needs_keeps_the_table_name_refused_after_the_order_is_replaced()
    {
        database.RequireAvailable();
        var query = QueryModel.Branches(Db).WhereExists<Leaf>((b, l) => l.BranchId == b.Id)
            .OrderByPredicate(b => Neemle.OrmLite.Db.Exists<Leaf>(l => l.BranchId == b.Id)).OrderBy(b => b.Id);

        Assert.Throws<ArgumentException>(() => query.AsCte("leaves"));
        Assert.Equal(new long[] { 2L, 3, 11 }, (await query.ToListAsync()).Select(b => b.Id).ToArray());
    }
}

public sealed class SqliteOrderReadsFootprintTests(SqliteDatabase database)
    : OrderReadsFootprintSuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresOrderReadsFootprintTests(PostgresDatabase database)
    : OrderReadsFootprintSuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;

// The cross-table JSON order needs a document type, which only PostgreSQL has.
public sealed class PostgresOrderJsonReadsFootprintTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    static PostgresOrderJsonReadsFootprintTests() =>
        OrmMeta.Register<OrderDoc>("order_docs", p => p == "Payload" ? "payload" : "id", ["id", "payload"]);

    private static JsonKeyOrdering Tier => new(new JsonKey("tier"), true, false, JsonValueOrder.Text, []);

    [SkippableFact]
    public async Task A_replaced_cross_table_json_order_leaves_the_table_name_free_and_an_added_one_keeps_it()
    {
        database.RequireAvailable();
        var db = database.Context;
        await database.ExecuteAsync("CREATE TABLE order_docs (id bigint PRIMARY KEY, payload jsonb NULL)");
        await database.ExecuteAsync("INSERT INTO order_docs VALUES (1, '{\"tier\":\"a\"}'), (2, '{\"tier\":\"b\"}')");
        var keyed = QueryModel.Branches(db).OrderByJsonKeyOf<OrderDoc>((b, d) => d.Id == b.Id, d => d.Payload, Tier);
        var added = QueryModel.Branches(db).OrderBy(b => b.Id)
            .ThenByJsonKeyOf<OrderDoc>((b, d) => d.Id == b.Id, d => d.Payload, Tier);

        Assert.Throws<ArgumentException>(() => keyed.AsCte("order_docs"));
        Assert.Throws<ArgumentException>(() => added.AsCte("order_docs"));
        var cte = keyed.OrderBy(b => b.Id).AsCte("order_docs");
        var swapped = added.OrderBy(b => b.Rank).AsCte("order_docs");

        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6, 10, 11, 20, 21 },
            (await db.Query(cte).OrderBy(b => b.Id).ToListAsync()).Select(b => b.Id).ToArray());
        Assert.Equal(10, (await db.Query(swapped).ToListAsync()).Count);
    }
}
