using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17z: read every column of a table named only at run time, with no entity class, no SQL text and no driver command. A
// host that learns a table's name while it runs (a data-subject export, a support tool) calls ReadTableAsync with the name and
// optional typed options: a ColumnPredicate, an order by column names and a Limit. The rows come back as TableRow over a
// TableSchema: the columns in the catalogue's order, each value of the provider's documented CLR type (an exact decimal, a Jsonb
// document, NULL as null), addressable by name. StreamTableAsync is the same read as a cold stream that holds one row at a time.
// The catalogue and the rows are read on one connection, inside a unit of work on the unit's own, so a unit sees its uncommitted
// row. The read is the table as stored (no soft-delete or mask of an entity applies), and the names are checked first: the
// library's own tables, an absent table and a column the table does not have are refused by name before the data statement runs.
// The table here is made by a migration and has no class; both providers print the same line.
internal static class TableReadDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var table = "tr_orders_" + Guid.NewGuid().ToString("N")[..8];
        await db.MigrateAsync([MigrationContribution.Of(
            "9031_tableread_" + table, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .CreateTable(table, t => t
                    .Column("id", ColumnType.Int64, false, true)
                    .Column("customer", ColumnType.Text)
                    .DecimalColumn("total", 12, 2)
                    .Column("note", ColumnType.Text)
                    .JsonbColumn("doc"))
                .InsertData(table, ["id", "customer", "total", "note", "doc"],
                    [1L, "c-17", 10.50m, "first", "{\"k\": 1}"],
                    [2L, "c-18", 3.25m, null, null],
                    [3L, "c-17", 99.00m, "third", "{\"k\": 3}"])
                .Nodes)]);

        // Every column of every row, in the catalogue's order, from a name the host holds as a string.
        var all = await db.ReadTableAsync(table, new TableReadOptions { OrderBy = [new TableOrder("id")] });
        var kinds = string.Join(",", all.Schema.Columns.Select(c => c.Kind));

        // A typed filter and an order by column names, the greatest total first.
        var mine = await db.ReadTableAsync(table, new TableReadOptions
        {
            Where = ColumnPredicate.Equal(ColumnValue.Column("customer"), ColumnValue.Text("c-17")),
            OrderBy = [new TableOrder("total", Descending: true)],
        });
        var mineIds = string.Join(",", mine.Rows.Select(r => r["id"]));

        // The stream: one row at a time; an exact decimal sums exactly.
        var sum = 0m;
        await foreach (var row in db.StreamTableAsync(table)) sum += (decimal)row["total"]!;

        // A unit of work reads its own uncommitted row on its connection; once disposed without a commit the table is as it was.
        int inside;
        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            await unit.ExecuteAsync(new Insert(new TableRef(table), [new ColumnRef("id"), new ColumnRef("customer")],
                [new ValuesRow([new IntLit(4), new StringLit("c-19")])]));
            inside = (await unit.ReadTableAsync(table)).Rows.Count;
        }
        var after = (await db.ReadTableAsync(table)).Rows.Count;

        // The names are checked before the data statement: the library's own table, an absent one and an unknown column.
        var library = await Refused<LibraryOwnedObjectException>(() => db.ReadTableAsync("schema_migrations"), _ => true);
        var absent = await Refused<TableReadException>(() => db.ReadTableAsync("no_such_table_" + table), e => e.Error == TableReadError.UnknownTable);
        var unknown = await Refused<TableReadException>(
            () => db.ReadTableAsync(table, new TableReadOptions { OrderBy = [new TableOrder("ghost")] }),
            e => e.Error == TableReadError.UnknownColumn && e.Column == "ghost");

        var ok = all.Rows.Count == 3 && kinds == "Int64,Text,Decimal,Text,Json"
            && all.Rows[1]["note"] is null && all.Rows[2]["total"] is 99.00m
            && mineIds == "3,1" && sum == 112.75m && inside == 4 && after == 3 && library && absent && unknown;
        Console.WriteLine(
            $"17z. whole-row read of a table with no class: {all.Rows.Count} rows of columns {kinds}, the filter and order gave ids {mineIds}, the stream summed {sum}, "
            + $"a unit saw {inside} rows and the table kept {after}; a library table refused {library}, an absent table refused {absent}, an unknown column refused {unknown}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task<bool> Refused<T>(Func<Task> call, Func<T, bool> expected) where T : Exception
    {
        try
        {
            await call();
            return false;
        }
        catch (T refusal)
        {
            return expected(refusal);
        }
    }
}
