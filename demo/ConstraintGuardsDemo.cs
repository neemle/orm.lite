using System.Data.Common;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17s: a migration body that can run twice. AddForeignKeyWithActions with ifNotExists adds the key only when the table holds no
// constraint of that name, and DropConstraint and DropForeignKeyGuarded with ifExists drop it only when it is there. Nothing is
// written as SQL text and no database-specific guard is needed: the library reads its own catalogue to decide (on
// PostgreSQL inside the migration's transaction, on SQLite from the stored table), so the same body, applied again as a
// later migration, changes nothing. A drop without ifExists of a constraint that is not there is the database's error.
internal static class ConstraintGuardsDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var parent = "cg_parent_" + token;
        var child = "cg_child_" + token;
        var key = "fk_cg_" + token;
        var create = MigrationContribution.Of(
            "9007_guard_tables_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .CreateTable(parent, t => t.Column("id", ColumnType.Int64, false, true))
                .CreateTable(child, t => t.Column("id", ColumnType.Int64, false, true).Column("parent_id", ColumnType.Int64))
                .InsertData(parent, ["id"], [1L])
                .InsertData(child, ["id", "parent_id"], [1L, 1L])
                .Nodes);
        MigrationContribution Guarded(string version) => MigrationContribution.Of(
            version + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider).AddForeignKeyWithActions(key, child, "parent_id", parent, "id", ifNotExists: true).Nodes);
        MigrationContribution Dropping(string version) => MigrationContribution.Of(
            version + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider).DropConstraint(child, key, ifExists: true).Nodes);

        await db.MigrateAsync([create, Guarded("9008_guard_add_")]);
        var added = await KindOfAsync(db, child, key) == CatalogConstraintKind.ForeignKey;

        // The same body again, as a later version: the key is there, so nothing runs and the row is untouched.
        await db.MigrateAsync([Guarded("9009_guard_add_again_")]);
        var again = await KindOfAsync(db, child, key) == CatalogConstraintKind.ForeignKey && await CountAsync(db, $"SELECT count(*) FROM {child}") == 1;

        await db.MigrateAsync([Dropping("9010_guard_drop_")]);
        var dropped = await KindOfAsync(db, child, key) is null;
        await db.MigrateAsync([Dropping("9011_guard_drop_again_")]);
        var droppedTwice = await KindOfAsync(db, child, key) is null;

        // Without ifExists the constraint's absence is the database's own error, and the migration is not recorded.
        var strict = MigrationContribution.Of(
            "9012_guard_strict_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider).DropConstraint(child, key, ifExists: false).Nodes);
        var refused = false;
        try
        {
            await db.MigrateAsync([strict]);
        }
        catch (Exception refusal) when (refusal is DbException or InvalidOperationException)
        {
            refused = true;
        }

        var ok = added && again && dropped && droppedTwice && refused;
        Console.WriteLine(
            $"17s. constraint guards: key added {added}, the same migration again changed nothing {again}, dropped {dropped}, "
            + $"the drop again left it dropped {droppedTwice}, a drop without ifExists of an absent key refused {refused}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static async Task<CatalogConstraintKind?> KindOfAsync(OrmContext db, string table, string name)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        return (await db.Provider.CreateCatalog(connection).ConstraintAsync(table, name))?.Kind;
    }

    private static async Task<long> CountAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
