using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

internal static class ValueMappingDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(args.FirstOrDefault() ?? "sqlite");
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            await db.MigrateAsync();
            await CreateTableAsync(db);
            var ticket = new DemoTicket
            {
                Id = Guid.NewGuid(), Title = "MiXeD", State = TicketState.Closed, LowerTitle = "assigned",
            };
            await DemoTicketOrm.InsertAsync(db, ticket);
            ok = await EnumAsync(db, ticket);
            ok &= await CalculatedAsync(db, ticket.Id);
            ok &= await IdentifierAsync(db);
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "value-mapping chapter ok; scratch removed" : "value-mapping chapter FAILED");
        return ok ? 0 : 1;
    }

    private static Task CreateTableAsync(OrmContext db)
    {
        var create = new MigrationBuilder(db.Provider).CreateTable("demo_tickets", t => t
            .Column("id", ColumnType.Uuid, false, true)
            .Column("title", ColumnType.Text, false)
            .Column("state", ColumnType.Text, false));
        return db.MigrateAsync(
            [MigrationContribution.Of("9199_demo_tickets", Reversibility.Reversible, create.Nodes)]);
    }

    private static async Task<bool> EnumAsync(OrmContext db, DemoTicket ticket)
    {
        var closed = await DemoTicketOrm.Query(db).Where(t => t.State == TicketState.Closed).CountAsync();
        var titled = new Where([new Compare(CompareOp.Equal, new ColumnRef("title"), new Param(0, ticket.Title))]);
        var read = new Select([new ColumnRef("state")], new TableRef("demo_tickets"), titled);
        var stored = await db.ScalarAsync<string>(read);
        await db.ExecuteAsync(new Update(new TableRef("demo_tickets"),
            [new Assignment(new ColumnRef("state"), new Param(0, "Lost"))],
            new Where([new Compare(CompareOp.Equal, new ColumnRef("title"), new Param(1, ticket.Title))])));
        var refused = await UnknownRefusedAsync(db, ticket.Id);
        var ok = closed == 1 && stored == "Closed" && refused;
        Console.WriteLine($"32a. enum column: stored as '{stored}', an unknown stored name is refused: {Word(ok)}");
        return ok;
    }

    private static async Task<bool> UnknownRefusedAsync(OrmContext db, Guid id)
    {
        try
        {
            await DemoTicketOrm.GetAsync(db, id);
            return false;
        }
        catch (OrmEnumValueException error) when (error.Value == "Lost" && error.Column == "state")
        {
            await db.ExecuteAsync(new Update(new TableRef("demo_tickets"),
                [new Assignment(new ColumnRef("state"), new Param(0, "Open"))],
                new Where([new Compare(CompareOp.Equal, new ColumnRef("state"), new Param(1, "Lost"))])));
            return true;
        }
    }

    private static async Task<bool> CalculatedAsync(OrmContext db, Guid id)
    {
        var read = await DemoTicketOrm.GetAsync(db, id);
        var ok = read?.LowerTitle == "mixed" && read.State == TicketState.Open;
        Console.WriteLine(
            $"32b. calculated field: LowerTitle reads '{read?.LowerTitle}', not what was assigned: {Word(ok)}");
        return ok;
    }

    private static async Task<bool> IdentifierAsync(OrmContext db)
    {
        var limited = db.Provider.Id == "postgres";
        var name = "demo_" + new string('n', 59);
        bool ok;
        try
        {
            var create = new MigrationBuilder(db.Provider).CreateTable(name, t => t.Column("id", ColumnType.Uuid));
            await db.MigrateAsync(
                [MigrationContribution.Of("9200_demo_long_name", Reversibility.Reversible, create.Nodes)]);
            var count = new Select([new Call(Fn.Count, [new Star()])], new TableRef(name));
            ok = !limited && await db.ScalarAsync<long>(count) == 0;
        }
        catch (IdentifierTooLongException refused) when (refused.Bytes == 64 && refused.Limit == 63)
        {
            ok = limited;
        }

        var what = limited ? "refused by name" : "accepted";
        Console.WriteLine($"32c. identifier limit: a 64-byte table name is {what}: {Word(ok)}");
        return ok;
    }

    private static string Word(bool ok) => ok ? "ok" : "FAILED";
}
