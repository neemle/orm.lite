using System.Data.Common;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17v: CHECK constraints, written as typed calls with no SQL text. CreateTable declares a named check on a column and one at the
// table level; a row that breaks one is the database's refusal and a row whose condition is NULL is accepted. AddCheckConstraint adds one
// to a table that already holds rows (the table is rebuilt on SQLite, one native statement on PostgreSQL): rows that already break the
// condition stop the add and leave the table as it was, and its ifNotExists form, applied again as a later version, changes nothing.
// DropCheckConstraint drops a check by name and only a check: the name of a unique constraint is refused and the constraint stays.
// The printed line is the same on both providers.
internal static class CheckConstraintsDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var items = "ck_item_" + token;
        var priceCheck = "ck_item_price_" + token;
        var stockCheck = "ck_item_stock_" + token;
        var codeKey = "uq_item_code_" + token;
        var capCheck = "ck_item_cap_" + token;
        string[] columns = ["id", "code", "price", "stock"];
        var create = MigrationContribution.Of(
            "9030_check_table_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .CreateTable(items, t => t
                    .Column("id", ColumnType.Int64, nullable: false, primaryKey: true)
                    .Column("code", ColumnType.Text)
                    .DecimalColumn("price", 12, 2)
                    .Column("stock", ColumnType.Int32)
                    .ColumnCheck("price", priceCheck, ColumnPredicate.GreaterOrEqual(ColumnValue.Column("price"), ColumnValue.Decimal(0m)))
                    .Check(stockCheck, ColumnPredicate.GreaterOrEqual(ColumnValue.Column("stock"), ColumnValue.Integer(0)))
                    .Unique(codeKey, "code"))
                .InsertData(items, columns, [1L, "a", 9.50m, 5], [2L, "b", 0.00m, 0], [3L, "c", null, null])
                .Nodes);
        await db.MigrateAsync([create]);

        var named = await KindOfAsync(db, items, priceCheck) == CatalogConstraintKind.Check && await KindOfAsync(db, items, stockCheck) == CatalogConstraintKind.Check;
        var nullPasses = await CountAsync(db, items) == 3;
        var columnRefused = await RefusedAsync(db, "9031_check_price_", token, b => b.InsertData(items, columns, [4L, "d", -0.01m, 1]));
        var tableRefused = await RefusedAsync(db, "9032_check_stock_", token, b => b.InsertData(items, columns, [5L, "e", 1.00m, -1]));
        var satisfied = await RefusedAsync(db, "9033_check_ok_", token, b => b.InsertData(items, columns, [6L, "f", 2.50m, 3])) is false;

        // One row of the table holds a stock over the cap, so the add is refused and nothing changes.
        await db.MigrateAsync([Step("9034_check_big_", token, db, b => b.InsertData(items, columns, [7L, "g", 1.00m, 20000]))]);
        var cap = ColumnPredicate.Less(ColumnValue.Column("stock"), ColumnValue.Integer(10000));
        var repeats = await RefusedAsync(db, "9035_check_cap_", token, b => b.AddCheckConstraint(items, capCheck, cap));
        var untouched = await KindOfAsync(db, items, capCheck) is null && await CountAsync(db, items) == 5;

        await db.MigrateAsync([Step("9036_check_fix_", token, db, b => b.DeleteData(items, "id", 7L))]);
        await db.MigrateAsync([Step("9037_check_add_", token, db, b => b.AddCheckConstraint(items, capCheck, cap))]);
        var added = await KindOfAsync(db, items, capCheck) == CatalogConstraintKind.Check && await CountAsync(db, items) == 4;
        var enforced = await RefusedAsync(db, "9038_check_enforced_", token, b => b.InsertData(items, columns, [8L, "h", 1.00m, 10000]));

        // The guarded form applied again as a later version finds the name taken and adds nothing.
        await db.MigrateAsync([Step("9039_check_again_", token, db, b => b.AddCheckConstraint(items, capCheck, cap, ifNotExists: true))]);
        var again = await KindOfAsync(db, items, capCheck) == CatalogConstraintKind.Check && await CountAsync(db, items) == 4;

        // A drop of a check names a check: the name of the unique constraint is refused and the constraint stays.
        var kindRefused = await RefusedAsync(db, "9040_check_kind_", token, b => b.DropCheckConstraint(items, codeKey));
        var uniqueStays = await KindOfAsync(db, items, codeKey) == CatalogConstraintKind.Unique;
        await db.MigrateAsync([Step("9041_check_drop_", token, db, b => b.DropCheckConstraint(items, capCheck))]);
        var dropped = await KindOfAsync(db, items, capCheck) is null;
        var accepted = await RefusedAsync(db, "9042_check_after_", token, b => b.InsertData(items, columns, [9L, "i", 1.00m, 10000])) is false;

        var ok = named && nullPasses && columnRefused && tableRefused && satisfied && repeats && untouched && added && enforced && again
            && kindRefused && uniqueStays && dropped && accepted;
        Console.WriteLine(
            $"17v. check constraints: column and table checks found {named}, a NULL condition accepted {nullPasses}, a row that breaks the column check refused {columnRefused}, "
            + $"one that breaks the table check refused {tableRefused}, a satisfying row taken {satisfied}, an add over a breaking row refused and nothing changed {repeats && untouched}, "
            + $"added after the fix {added}, enforced {enforced}, the guarded add again changed nothing {again}, a drop of a unique name refused {kindRefused && uniqueStays}, "
            + $"dropped by name {dropped}, a row the check refused accepted after the drop {accepted}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static MigrationContribution Step(string version, string token, OrmContext db, Action<MigrationBuilder> up)
    {
        var builder = new MigrationBuilder(db.Provider);
        up(builder);
        return MigrationContribution.Of(version + token, Reversibility.Irreversible, builder.Nodes);
    }

    // The migration is refused by the database or by the library, and so recorded as not applied.
    private static async Task<bool> RefusedAsync(OrmContext db, string version, string token, Action<MigrationBuilder> up)
    {
        try
        {
            await db.MigrateAsync([Step(version, token, db, up)]);
            return false;
        }
        catch (Exception refusal) when (refusal is DbException or InvalidOperationException)
        {
            return true;
        }
    }

    private static async Task<CatalogConstraintKind?> KindOfAsync(OrmContext db, string table, string name)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        return (await db.Provider.CreateCatalog(connection).ConstraintAsync(table, name))?.Kind;
    }

    private static async Task<long> CountAsync(OrmContext db, string table)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT count(*) FROM {table}";
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
