// What this file shows
//   One exception for a broken constraint, on SQLite and on PostgreSQL (chapter 17i of the output, between the row-lock
//   wait case and the statement report). Four writes the database refuses, one per kind, each caught as the same
//   ConstraintViolationException.
//
// Library features exercised here
//   ConstraintViolationException and ConstraintViolationKind (Unique, ForeignKey, Check, NotNull): thrown by every write
//       of the library instead of the database driver's exception for those four kinds. Kind says which constraint broke;
//       ConstraintName, Table and Column are what the provider's driver reports, and null where it does not (SQLite
//       reports the kind only, PostgreSQL the constraint and table, and the column of a not-null column). The driver's own
//       exception is InnerException, unchanged. The message holds identifiers and no row value.
//   The unique case is a second insert of a composite key (StockLine), the not-null case a null text in a required
//       column (Invoice.Customer), the foreign key case a child of a parent that is not there (ForeignKeyChild). The
//       library declares no CHECK constraint yet, so the check case is a table the demo makes with its own DDL and writes
//       through the row-form OrmExec.InsertAsync with a hand-built EntityDescriptor.
//   What it prints: the kinds and, for the unique case, the constraint name the provider reports ("none" on SQLite).

using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

internal static class ConstraintViolationChapter
{
    private const string Table = "demo_checked_amounts";

    public static async Task<bool> RunAsync(OrmContext db)
    {
        var warehouse = Guid.NewGuid();
        await StockLineOrm.InsertAsync(db, new StockLine { WarehouseId = warehouse, Sku = "bolt", Quantity = 1 });
        var unique = await RefusedAsync(() => StockLineOrm.InsertAsync(db,
            new StockLine { WarehouseId = warehouse, Sku = "bolt", Quantity = 2 }));
        var notNull = await RefusedAsync(() => InvoiceOrm.InsertAsync(db, new Invoice { Customer = null! }));
        var foreign = await RefusedAsync(() => ForeignKeyChildOrm.InsertAsync(db,
            new ForeignKeyChild { Id = Guid.NewGuid(), ParentId = Guid.NewGuid() }));
        var check = await CheckAsync(db);

        var name = unique?.ConstraintName ?? "none";
        Console.WriteLine($"17i. constraint violations: {unique?.Kind}, {foreign?.Kind}, {check?.Kind}, {notNull?.Kind}; "
            + $"constraint named by '{db.Provider.Id}' for the duplicate key: {name}");
        var driverKept = unique?.InnerException is not null && check?.InnerException is not null;
        var named = db.Provider.Id == "postgres"
            ? unique?.ConstraintName is not null && unique.Table == "demo_stock_lines" && check?.ConstraintName == "ck_demo_amount"
              && notNull?.Column == "customer"
            : unique?.ConstraintName is null && unique?.Table is null && unique?.Column is null;
        Console.WriteLine($"     the driver's exception is kept as the inner exception: {driverKept}");
        return unique?.Kind == ConstraintViolationKind.Unique && foreign?.Kind == ConstraintViolationKind.ForeignKey
            && check?.Kind == ConstraintViolationKind.Check && notNull?.Kind == ConstraintViolationKind.NotNull
            && driverKept && named;
    }

    private static async Task<ConstraintViolationException?> CheckAsync(OrmContext db)
    {
        await Run(db, $"CREATE TABLE IF NOT EXISTS {Table} (id bigint PRIMARY KEY, amount integer NOT NULL, "
            + "CONSTRAINT ck_demo_amount CHECK (amount >= 0))");
        try
        {
            var amounts = EntityDescriptor.Of("CheckedAmount", Table, false)
                .Property("Id", "id", ColumnType.Int64, false, true)
                .Property("Amount", "amount", ColumnType.Int32, false, false);
            return await RefusedAsync(() => OrmExec.InsertAsync(db, amounts, [1L, -5]));
        }
        finally
        {
            await Run(db, $"DROP TABLE {Table}");
        }
    }

    private static async Task Run(OrmContext db, string sql)
    {
        await using var command = db.DataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<ConstraintViolationException?> RefusedAsync(Func<Task> write)
    {
        try
        {
            await write();
        }
        catch (ConstraintViolationException refused)
        {
            return refused;
        }
        return null;
    }
}
