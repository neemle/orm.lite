using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit;

// A document row an order term reads through a correlated scalar subquery (OrderByJsonKeyOf).
public sealed record OrderDoc(long Id, Jsonb? Payload);

// ORML-301: the tables a query reads follow its clauses. An order that replaces the ordering takes the reads of the terms
// it replaces away with them (a read another clause still needs stays), so a name the statement no longer reads is free
// for a common table expression; a name the statement still reads is refused as before.
public sealed class OrderReadsFootprintTests
{
    private const string Refusal = "would hide the table it reads";

    static OrderReadsFootprintTests() =>
        OrmMeta.Register<OrderDoc>("order_docs", p => p == "Payload" ? "payload" : "id", ["id", "payload"]);

    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    private static OrmContext Db(ISqlProvider provider) => new(new ScriptedDataSource(), provider);

    private static Query<Branch> ByLeaves(OrmContext db) =>
        Model.Branches(db).OrderByPredicate(b => Neemle.OrmLite.Db.Exists<Leaf>(l => l.BranchId == b.Id));

    private static JsonKeyOrdering Tier => new(new JsonKey("tier"), false, false, JsonValueOrder.Text, []);

    private static void Refused(Func<object> name) =>
        Assert.Contains(Refusal, Assert.Throws<ArgumentException>(() => name()).Message, StringComparison.Ordinal);

    [Fact]
    public void An_order_that_replaces_the_ordering_frees_the_name_of_the_table_it_read()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);

            var cte = ByLeaves(db).OrderBy(b => b.Id).AsCte("leaves");

            var text = db.Query(cte).RenderSelect();
            Assert.StartsWith("WITH \"leaves\" AS (", text, StringComparison.Ordinal);
            Assert.DoesNotContain("EXISTS", text, StringComparison.Ordinal);
            Assert.NotNull(ByLeaves(db).OrderByDescending(b => b.Id).AsCte("leaves"));
            Assert.NotNull(ByLeaves(db).OrderByPredicate(b => b.Rank > 1).AsCte("leaves"));
        }
    }

    [Fact]
    public void An_order_that_is_not_replaced_keeps_its_read_and_its_refusal()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);

            Refused(() => ByLeaves(db).AsCte("leaves"));
            Refused(() => ByLeaves(db).AsCte("LEAVES"));
            Refused(() => ByLeaves(db).ThenBy(b => b.Id).AsCte("leaves"));
            Refused(() => Model.Branches(db).OrderBy(b => b.Id)
                .ThenByPredicate(b => Neemle.OrmLite.Db.Exists<Leaf>(l => l.BranchId == b.Id)).AsCte("leaves"));
        }
    }

    [Fact]
    public void A_replacing_order_swaps_the_read_it_took_in()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);
            var query = ByLeaves(db).OrderByPredicate(b => Neemle.OrmLite.Db.Exists<Loose>(x => x.ParentId == b.Id));

            Assert.NotNull(query.AsCte("leaves"));
            Refused(() => query.AsCte("loose"));
            Assert.NotNull(query.ThenBy(b => b.Id).OrderBy(b => b.Rank).AsCte("loose"));
        }
    }

    [Fact]
    public void An_added_term_that_is_later_replaced_frees_its_read_too()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);
            var query = Model.Branches(db).OrderBy(b => b.Id)
                .ThenByPredicate(b => Neemle.OrmLite.Db.Exists<Leaf>(l => l.BranchId == b.Id));

            Refused(() => query.AsCte("leaves"));
            Assert.NotNull(query.OrderBy(b => b.Rank).AsCte("leaves"));
        }
    }

    [Fact]
    public void A_read_another_clause_still_needs_stays_after_the_order_is_replaced()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);

            var query = Model.Branches(db).WhereExists<Leaf>((b, l) => l.BranchId == b.Id)
                .OrderByPredicate(b => Neemle.OrmLite.Db.Exists<Leaf>(l => l.BranchId == b.Id)).OrderBy(b => b.Id);

            Refused(() => query.AsCte("leaves"));
        }
    }

    [Fact]
    public void A_second_replacing_order_does_not_give_back_the_reads_of_the_first_one_again()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);

            var query = Model.Branches(db).WhereExists<Leaf>((b, l) => l.BranchId == b.Id)
                .OrderByPredicate(b => Neemle.OrmLite.Db.Exists<Leaf>(l => l.BranchId == b.Id))
                .OrderBy(b => b.Id)
                .OrderBy(b => b.Rank);

            Refused(() => query.AsCte("leaves"));
        }
    }

    [Fact]
    public void A_translation_that_fails_and_is_rolled_back_keeps_the_count_of_a_table_two_clauses_read()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);
            var query = Model.Branches(db).WhereExists<Leaf>((b, l) => l.BranchId == b.Id)
                .OrderByPredicate(b => Neemle.OrmLite.Db.Exists<Leaf>(l => l.BranchId == b.Id));

            Assert.ThrowsAny<Exception>(() => query.Where(
                b => Neemle.OrmLite.Db.Exists<Loose>(x => x.ParentId == b.Id) && b.Name.Length > 1));
            query.OrderBy(b => b.Id);

            Refused(() => query.AsCte("leaves"));
        }
    }

    [Fact]
    public void An_order_term_that_fails_leaves_the_earlier_order_and_its_reads_as_they_were()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);
            var query = ByLeaves(db);

            Assert.ThrowsAny<Exception>(() => query.OrderByPredicate(
                b => Neemle.OrmLite.Db.Exists<Loose>(x => x.ParentId == b.Id) && b.Name.Length > 1));

            Refused(() => query.AsCte("leaves"));
            Assert.NotNull(query.AsCte("loose"));
        }
    }

    [Fact]
    public void A_cross_table_json_order_follows_the_same_rule()
    {
        var db = Db(PostgresProvider.Instance);
        Query<Branch> Keyed() => Model.Branches(db)
            .OrderByJsonKeyOf<OrderDoc>((b, d) => d.Id == b.Id, d => d.Payload, Tier);

        Refused(() => Keyed().AsCte("order_docs"));
        Assert.NotNull(Keyed().OrderBy(b => b.Id).AsCte("order_docs"));
        Assert.NotNull(Keyed().OrderByJsonKeyOf<OrderDoc>((b, d) => d.Id == b.Id, d => d.Payload, Tier).AsCte("leaves"));
        var added = Model.Branches(db).OrderBy(b => b.Id)
            .ThenByJsonKeyOf<OrderDoc>((b, d) => d.Id == b.Id, d => d.Payload, Tier);
        Refused(() => added.AsCte("order_docs"));
        Assert.NotNull(added.OrderBy(b => b.Rank).AsCte("order_docs"));
    }
}
