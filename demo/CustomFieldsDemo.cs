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
        return first.Count == 6 && first.Get<string>("Tier") == "gold" && first.Get<int>("seats") == 25 && price == "1.50"
            && first.Get<DateOnly>("renews") == new DateOnly(2027, 1, 31) && tags == "vip/eu" && limit == 25
            && after.Get<int>("seats") == 30 && after.Get<string>("region") == "eu" && !after.Contains("Tier") && after.Count == 6
            && misfit == "CustomFieldException: int, stored string" && badName == "ArgumentException";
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
