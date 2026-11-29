// What this file shows
//   Chapter 17e: three mapping shapes, each through the ordinary generated repository (MappingModels.cs holds the models).
//   - Embedded value objects: an Order's shipping and billing Address live in the order's own row; a lambda filters on a
//     leaf (o => o.Shipping.City == ...), and a cleared Billing reads back as null.
//   - Single-table inheritance: mail and push alerts share demo_alerts; the root query returns both concrete types, a
//     variant query filters on the kind column in SQL, and a variant cannot read another variant's row by key.
//   - External mapping: Partner, a class with no ORM attribute, is stored through its marker PartnerMap with renamed columns.
//   Prints three lines; the same on SQLite and PostgreSQL.

using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

internal static class MappingChapter
{
    public static async Task<bool> RunAsync(OrmContext db)
    {
        var embedded = await EmbeddedAsync(db);
        var family = await FamilyAsync(db);
        var external = await ExternalAsync(db);
        return embedded && family && external;
    }

    private static async Task<bool> EmbeddedAsync(OrmContext db)
    {
        var city = "city " + Guid.NewGuid().ToString("N");
        var order = new Order
        {
            Id = Guid.NewGuid(),
            Shipping = new Address { Street = "Main 1", City = city },
            Billing = new Address { Street = "Bank 2", City = "Kyiv" },
        };
        await OrderOrm.InsertAsync(db, order);
        var shipped = await OrderOrm.Query(db).Where(o => o.Shipping.City == city).ToListAsync();
        order.Billing = null;
        await OrderOrm.UpdateAsync(db, order);
        var read = await OrderOrm.GetAsync(db, order.Id);
        var ok = shipped.Count == 1 && shipped[0].Billing?.Street == "Bank 2"
            && read?.Shipping.Street == "Main 1" && read.Billing is null;
        await OrderOrm.DeleteAsync(db, order.Id);
        Console.WriteLine($"17e. embedded: filtered on a leaf {shipped.Count == 1}, cleared billing reads null {read?.Billing is null}");
        return ok;
    }

    private static async Task<bool> FamilyAsync(OrmContext db)
    {
        var mail = new MailAlert { Id = Guid.NewGuid(), Text = "hello", To = "ops@example.org" };
        var push = new PushAlert { Id = Guid.NewGuid(), Text = "ping", Badge = 3 };
        await AlertOrm.InsertAsync(db, mail);
        await PushAlertOrm.InsertAsync(db, push);
        var all = await AlertOrm.Query(db).Where(a => a.Id == mail.Id || a.Id == push.Id).OrderBy(a => a.Text).ToListAsync();
        var pushes = await PushAlertOrm.Query(db).Where(p => p.Id == mail.Id || p.Id == push.Id).CountAsync();
        var crossRead = await MailAlertOrm.GetAsync(db, push.Id);
        var ok = all is [MailAlert { To: "ops@example.org" }, PushAlert { Badge: 3 }] && pushes == 1 && crossRead is null;
        await AlertOrm.DeleteAsync(db, mail.Id);
        await AlertOrm.DeleteAsync(db, push.Id);
        Console.WriteLine($"     single table: root read {string.Join(",", all.Select(a => a.GetType().Name))}, "
            + $"push rows {pushes}, mail read of a push key null {crossRead is null}");
        return ok;
    }

    private static async Task<bool> ExternalAsync(OrmContext db)
    {
        var partner = new Partner { Code = Guid.NewGuid(), Name = "Acme", Comment = "kept in memory only" };
        await PartnerMap.InsertAsync(db, partner);
        var read = await PartnerMap.Query(db).Where(p => p.Code == partner.Code).ToListAsync();
        var ok = read is [{ Name: "Acme", Comment: "" }];
        await PartnerMap.DeleteAsync(db, partner.Code);
        Console.WriteLine($"     external mapping: stored and read an attribute-free model {ok}");
        return ok;
    }
}
