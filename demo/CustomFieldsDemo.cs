// What this file shows
//   Chapter 17aa of the output: custom fields, the extensible fields an application defines for an entity, kept by the ORM in one
//   hidden JSON column and handled as named, typed values. Nothing here names a database: the same code and the same
//   printed line on SQLite and on PostgreSQL.
//
// Library features exercised here
//   A CustomFields property on a table entity (DemoCustomer.Fields): the generated baseline creates one NOT NULL JSON column
//       with the empty object as its default (jsonb on PostgreSQL, JSON text on SQLite). The code never handles JSON text, a
//       Jsonb or a codec.
//   Set / Get / TryGet / Remove on the bag: a string, an int, a decimal (1.50 keeps its scale), a DateOnly, a list of strings
//       and a JsonLiteValue (the Neemle.JsonLite value the library is built on, here a nested document).
//   Query().SetCustomField and RemoveCustomField: one key changes in one UPDATE and a key another writer committed in
//       between stays; a whole-entity update would have replaced the stored object.
//   What is refused: a read that does not fit is a CustomFieldException naming the field, the type and the stored kind, and a
//       name outside [A-Za-z_][A-Za-z0-9_]{0,62} is an ArgumentException before any statement.
//   Db.CustomField<T>, Db.CustomFieldHas and Db.CustomFieldContains in a query (a second line of the chapter): a filter and an
//       order on a field by its type, a field that is absent or holds another kind (a string where a number is asked for)
//       reading as NULL, a field that is a list tested for a value. The same rows come back, in the same order, on both
//       providers, and the code names no JSON text, key path or provider SQL.
//   IndexTerm.CustomFieldOf<T> in a migration (a third line of the chapter, ORML-312): the migration indexes the tier and
//       the seats of the customers by naming the entity, the field and its type, never the hidden column's JSON expression.
//       The read of the second line is then planned over those indexes on both providers (SQLite: EXPLAIN QUERY PLAN;
//       PostgreSQL: a plan with sequential scans switched off in the demo's own session), and the revert drops them.

using Neemle.JsonLite;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

[Table("demo_customers")]
public sealed class DemoCustomer
{
    [Key] public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public CustomFields Fields { get; set; } = new();
}

internal static class CustomFieldsChapter
{
    public static async Task<bool> RunAsync(OrmContext db)
    {
        var customer = new DemoCustomer { Id = Guid.NewGuid(), Name = "Acme" };
        customer.Fields
            .Set("Tier", "gold")
            .Set("seats", 25)
            .Set("price", 1.50m)
            .Set("renews", new DateOnly(2027, 1, 31))
            .Set<IReadOnlyList<string>>("tags", ["vip", "eu"])
            .Set("plan", JsonLiteValue.Parse("{\"limits\":{\"seats\":25,\"storage\":\"10GB\"}}"));
        await DemoCustomerOrm.InsertAsync(db, customer);
        var first = (await DemoCustomerOrm.GetAsync(db, customer.Id))!.Fields;
        var limit = first.Get<JsonLiteValue>("plan")["limits"]!["seats"]!.GetInt32();

        // One key per statement; another writer's key (region) is committed between the read and the second statement and stays.
        var one = () => DemoCustomerOrm.Query(db).Where(c => c.Id == customer.Id);
        await one().SetCustomField(c => c.Fields, "seats", 30).UpdateAsync();
        await one().SetCustomField(c => c.Fields, "region", "eu").UpdateAsync();
        await one().RemoveCustomField(c => c.Fields, "Tier").UpdateAsync();
        var after = (await DemoCustomerOrm.GetAsync(db, customer.Id))!.Fields;

        var misfit = Capture(() => after.Get<int>("renews"));
        var badName = Capture(() => after.Set("bad name", 1));
        var tags = string.Join("/", first.Get<IReadOnlyList<string>>("tags"));
        var price = first.Get<decimal>("price").ToString(System.Globalization.CultureInfo.InvariantCulture);

        Console.WriteLine($"17aa. custom fields: stored {first.Count} fields, read back tier {first.Get<string>("Tier")}, {first.Get<int>("seats")} seats, price {price}, renews {first.Get<DateOnly>("renews"):yyyy-MM-dd}, tags {tags}, plan limit {limit}; "
            + $"after one-key writes seats {after.Get<int>("seats")}, region {after.Get<string>("region")}, tier {(after.Contains("Tier") ? "kept" : "removed")} and {after.Count} fields; "
            + $"reading renews as int is refused ({misfit}); a bad name is refused ({badName})");
        return await QueriesAsync(db) && first.Count == 6 && first.Get<string>("Tier") == "gold" && first.Get<int>("seats") == 25 && price == "1.50"
            && first.Get<DateOnly>("renews") == new DateOnly(2027, 1, 31) && tags == "vip/eu" && limit == 25
            && after.Get<int>("seats") == 30 && after.Get<string>("region") == "eu" && !after.Contains("Tier") && after.Count == 6
            && misfit == "CustomFieldException: int, stored string" && badName == "ArgumentException";
    }

    // Three more customers of one batch, then filters and orders over their fields. A field that is absent, or holds another
    // kind than the query asks for, is NULL: it matches no comparison and an order puts it last.
    private static async Task<bool> QueriesAsync(OrmContext db)
    {
        var batch = Guid.NewGuid();
        async Task Add(string name, Action<CustomFields> set)
        {
            var customer = new DemoCustomer { Id = Guid.NewGuid(), Name = name };
            customer.Fields.Set("batch", batch);
            set(customer.Fields);
            await DemoCustomerOrm.InsertAsync(db, customer);
        }
        await Add("Beta", f => f.Set("Tier", "silver").Set("seats", 12).Set("renews", new DateOnly(2026, 6, 30)).Set<IReadOnlyList<string>>("tags", ["eu"]));
        await Add("Cobalt", f => f.Set("Tier", "gold").Set("seats", 40).Set("renews", new DateOnly(2026, 3, 31)).Set<IReadOnlyList<string>>("tags", ["vip", "eu"]));
        await Add("Delta", f => f.Set("seats", "n/a"));
        var mine = () => DemoCustomerOrm.Query(db).Where(c => Db.CustomField<Guid>(c.Fields, "batch") == batch);
        string Names(IEnumerable<DemoCustomer> rows) => string.Join(",", rows.Select(c => c.Name));

        var big = Names(await mine().Where(c => Db.CustomField<int?>(c.Fields, "seats") >= 10)
            .OrderByDescending(c => Db.CustomField<int?>(c.Fields, "seats")).ToListAsync());
        var gold = Names(await mine().Where(c => Db.CustomField<string?>(c.Fields, "Tier") == "gold").ToListAsync());
        var untiered = Names(await mine().Where(c => Db.CustomField<string?>(c.Fields, "Tier") == null).ToListAsync());
        var dated = (await mine().Where(c => Db.CustomFieldHas(c.Fields, "renews")).ToListAsync()).Count;
        var vip = Names(await mine().Where(c => Db.CustomFieldContains(c.Fields, "tags", "vip")).ToListAsync());
        var notVip = Names(await mine().Where(c => !Db.CustomFieldContains(c.Fields, "tags", "vip")).OrderBy(c => c.Name).ToListAsync());
        var byRenewal = Names(await mine().OrderBy(c => Db.CustomField<DateOnly?>(c.Fields, "renews")).ThenBy(c => c.Name).ToListAsync());
        var notANumber = Names(await mine().Where(c => Db.CustomField<int?>(c.Fields, "seats") != null && Db.CustomField<int?>(c.Fields, "seats") < 1000)
            .OrderBy(c => c.Name).ToListAsync());

        Console.WriteLine($"17aa. custom fields in queries: seats >= 10 by seats descending {big}; tier gold {gold}; no tier {untiered}; {dated} with a renewal date; "
            + $"tag vip {vip}, other {notVip}; by renewal date, none last {byRenewal}; seats under 1000 {notANumber} (Delta's \"n/a\" is not a number, so it is NULL and matches nothing)");
        return await IndexAsync(db, mine) && big == "Cobalt,Beta" && gold == "Cobalt" && untiered == "Delta" && dated == 2 && vip == "Cobalt"
            && notVip == "Beta,Delta" && byRenewal == "Cobalt,Beta,Delta" && notANumber == "Beta,Cobalt";
    }

    // A migration indexes two custom fields of the customers: the tier as text and the seats as a number. The reads that filter on
    // them (the ones of the line above) are planned over the indexes, answer the same rows as before, and the revert drops both.
    private static async Task<bool> IndexAsync(OrmContext db, Func<Query<DemoCustomer>> mine)
    {
        var sqlite = db.Provider.Id == "sqlite";
        var token = Guid.NewGuid().ToString("N")[..8];
        var tier = "ix_demo_customers_tier_" + token;
        var seats = "ix_demo_customers_seats_" + token;
        var migration = MigrationContribution.Of(
            "9020_customer_field_indexes_" + token, Reversibility.Reversible,
            new MigrationBuilder(db.Provider)
                .CreateIndex(tier, "demo_customers", IndexTerm.CustomFieldOf<string>(DemoCustomerOrm.Descriptor, "Tier"))
                .CreateIndex(seats, "demo_customers", IndexTerm.CustomFieldOf<int>(DemoCustomerOrm.Descriptor, "seats")).Nodes);
        await db.MigrateAsync([migration]);

        var gold = DemoCustomerOrm.Query(db).Where(c => Db.CustomField<string?>(c.Fields, "Tier") == "gold");
        var large = DemoCustomerOrm.Query(db).Where(c => Db.CustomField<int?>(c.Fields, "seats") >= 10);
        var tierPlanned = Planned(await PlanAsync(db, sqlite, gold.CompileSelect()), tier, sqlite);
        var seatsPlanned = Planned(await PlanAsync(db, sqlite, large.CompileSelect()), seats, sqlite);
        var golds = await mine().Where(c => Db.CustomField<string?>(c.Fields, "Tier") == "gold").CountAsync();
        var larges = await mine().Where(c => Db.CustomField<int?>(c.Fields, "seats") >= 10).CountAsync();

        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, migration);
        var dropped = await DefinitionAsync(db, sqlite, tier) is null && await DefinitionAsync(db, sqlite, seats) is null;

        var ok = tierPlanned && seatsPlanned && golds == 1 && larges == 2 && dropped;
        Console.WriteLine(
            $"17aa. custom field index: a migration indexes the tier and the seats with IndexTerm.CustomFieldOf, the read of tier gold is planned over the tier index {tierPlanned} and finds {golds}, "
            + $"seats >= 10 is planned over the seats index {seatsPlanned} and finds {larges}, the revert drops both {dropped}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task<string?> DefinitionAsync(OrmContext db, bool sqlite, string index)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sqlite
            ? $"SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '{index}'"
            : $"SELECT indexdef FROM pg_indexes WHERE indexname = '{index}'";
        return await command.ExecuteScalarAsync() as string;
    }

    // SQLite's EXPLAIN QUERY PLAN, and on PostgreSQL the plan with sequential scans switched off in this session only (a small
    // table would otherwise be scanned whatever indexes it has), of a compiled read with its parameters bound.
    // The plan names the index and, on PostgreSQL, holds the Index Cond that matched the read to the index expression.
    private static bool Planned(string plan, string index, bool sqlite) =>
        plan.Contains(index, StringComparison.Ordinal) && (sqlite || plan.Contains("Index Cond", StringComparison.Ordinal));

    private static async Task<string> PlanAsync(OrmContext db, bool sqlite, Statement statement)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        if (!sqlite)
        {
            await using var off = connection.CreateCommand();
            off.CommandText = "SET enable_seqscan = off";
            await off.ExecuteNonQueryAsync();
        }
        await using var command = connection.CreateCommand();
        command.CommandText = (sqlite ? "EXPLAIN QUERY PLAN " : "EXPLAIN ") + statement.Text;
        foreach (var parameter in statement.Parameters)
        {
            var bound = command.CreateParameter();
            bound.ParameterName = "@" + parameter.Name;
            bound.Value = parameter.Value ?? DBNull.Value;
            command.Parameters.Add(bound);
        }
        var plan = new System.Text.StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) plan.Append(reader.GetValue(sqlite ? 3 : 0)).Append('\n');
        return plan.ToString();
    }

    private static string Capture(Action action)
    {
        try
        {
            action();
            return "no error";
        }
        catch (CustomFieldException e)
        {
            return $"CustomFieldException: {e.Expected}, stored {e.Stored}";
        }
        catch (ArgumentException)
        {
            return "ArgumentException";
        }
    }
}
