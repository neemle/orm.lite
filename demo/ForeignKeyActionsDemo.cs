using System.Data.Common;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17p: a foreign key states what happens to its rows when the parent goes, and can span several columns, with typed
// arguments on the migration builder and no SQL. One migration makes a parent table, a table whose key is two columns
// (with a unique index over them, which a key over several columns needs on the referenced side), and two child tables:
// one whose key is ON DELETE SET NULL and one whose two-column key is ON DELETE CASCADE. The chapter then deletes a parent
// and observes the first, writes a row that matches only half of the two-column key and sees the database refuse it,
// deletes one pair and observes the second, and reads the keys back from the catalog. The migration's derived Down drops
// everything again. The tables carry a random suffix so a repeated run starts clean.
internal static class ForeignKeyActionsDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var version = "9002_fk_actions_" + token;
        var (parents, pairs, orders, lines) = ($"fk_parents_{token}", $"fk_pairs_{token}", $"fk_orders_{token}", $"fk_lines_{token}");

        var builder = new MigrationBuilder(db.Provider)
            .CreateTable(parents, t => t.Column("id", ColumnType.Int64, false, true))
            .CreateTable(pairs, t => t.Column("a", ColumnType.Int64, false).Column("b", ColumnType.Int64, false))
            .CreateUniqueIndex("uq_" + pairs, pairs, "a", "b")
            .CreateTable(orders, t => t.Column("id", ColumnType.Int64, false, true).Column("parent_id", ColumnType.Int64))
            .CreateTable(lines, t => t.Column("id", ColumnType.Int64, false, true).Column("a", ColumnType.Int64).Column("b", ColumnType.Int64))
            // One column, one action: the order rows stay and lose their parent. SET NULL needs a nullable column.
            .AddForeignKeyWithActions("fk_" + orders, orders, "parent_id", parents, "id", ReferentialAction.SetNull)
            // Two columns, given as lists: a line belongs to one pair, so deleting the pair deletes its lines.
            .AddCompositeForeignKey("fk_" + lines, lines, ["a", "b"], pairs, ["a", "b"], ReferentialAction.Cascade);
        var migration = MigrationContribution.Of(version, Reversibility.Reversible, builder.Nodes);
        await db.MigrateAsync([migration]);

        await ApplyAsync(db, b => b
            .InsertData(parents, ["id"], [1L], [2L])
            .InsertData(pairs, ["a", "b"], [1L, 10L], [1L, 11L], [2L, 20L])
            .InsertData(orders, ["id", "parent_id"], [1L, 1L], [2L, 1L], [3L, 2L])
            .InsertData(lines, ["id", "a", "b"], [1L, 1L, 10L], [2L, 1L, 11L], [3L, 2L, 20L]));

        // The row (1, 20) matches the first column of one pair and the second column of another, and is neither: refused.
        var halfMatch = await RefusedAsync(db, b => b.InsertData(lines, ["id", "a", "b"], [9L, 1L, 20L]));
        var linesKept = await CountAsync(db, lines, "1 = 1") == 3;

        // Deleting parent 1 sets the parent of its two orders to NULL; the third order, of parent 2, is not touched.
        await ApplyAsync(db, b => b.DeleteData(parents, "id", 1L));
        var orphaned = await CountAsync(db, orders, "parent_id IS NULL");
        var orderRows = await CountAsync(db, orders, "1 = 1");

        // Deleting the pair (1, 10) deletes the line over both columns, not the other line that shares a = 1.
        await ApplyAsync(db, b => b.DeleteData(pairs, "b", 10L));
        var linesLeft = await CountAsync(db, lines, "1 = 1");
        var siblingKept = await CountAsync(db, lines, "a = 1 AND b = 11") == 1;

        var key = await KeyOfAsync(db, lines);
        var readBack = key is { OnDelete: ReferentialAction.Cascade, OnUpdate: ReferentialAction.NoAction }
            && key.Columns.SequenceEqual(["a", "b"]) && key.ReferencedColumns.SequenceEqual(["a", "b"]);

        // The derived Down drops the keys, then the tables.
        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, migration);
        var reverted = await CountAsync(db, "schema_migrations", $"version = '{version}'") == 0;

        var ok = halfMatch && linesKept && orphaned == 2 && orderRows == 3 && linesLeft == 2 && siblingKept && readBack && reverted;
        Console.WriteLine(
            $"17p. foreign key actions: set null left {orphaned} of {orderRows} orders without a parent, the half-matching "
            + $"row was refused {halfMatch}, deleting one pair left {linesLeft} of 3 lines, the two-column key reads back "
            + $"as {key?.OnDelete} over ({string.Join(", ", key?.Columns ?? [])}): {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static Task ApplyAsync(OrmContext db, Action<MigrationBuilder> change)
    {
        var builder = new MigrationBuilder(db.Provider);
        change(builder);
        return MigrationRunner.ApplyAsync(db.DataSource, db.Provider, builder.Nodes);
    }

    // Whether the database refuses the write as a broken foreign key: the migration runner lets the driver's exception
    // through, and the provider names its kind in the one provider-neutral way (SQLite and PostgreSQL alike).
    private static async Task<bool> RefusedAsync(OrmContext db, Action<MigrationBuilder> change)
    {
        try
        {
            await ApplyAsync(db, change);
            return false;
        }
        catch (DbException refusal)
        {
            return db.Provider.ClassifyConstraintViolation(refusal)?.Kind == ConstraintViolationKind.ForeignKey;
        }
    }

    private static async Task<CatalogForeignKey?> KeyOfAsync(OrmContext db, string table)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        return (await db.Provider.CreateCatalog(connection).ForeignKeysAsync(table)).SingleOrDefault();
    }

    private static async Task<long> CountAsync(OrmContext db, string table, string where)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT count(*) FROM {table} WHERE {where}";
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
