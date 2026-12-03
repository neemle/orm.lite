using System.Data.Common;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17y: unique constraints and composite keys, written as typed calls with no SQL text. CreateTable declares a composite
// PrimaryKey and a named multi-column Unique constraint; AddUniqueConstraint adds one to a table that already holds rows (the
// table is rebuilt on SQLite, one native statement on PostgreSQL) and its ifNotExists form, applied again as a later version,
// changes nothing. A repeated pair or tuple is the database's refusal, and rows that already repeat the tuple stop the add and
// leave the table as it was. The printed line is the same on both providers.
internal static class UniqueConstraintsDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var lines = "uq_line_" + token;
        var people = "uq_person_" + token;
        var skuKey = "uq_line_sku_" + token;
        var emailKey = "uq_person_email_" + token;
        var create = MigrationContribution.Of(
            "9013_unique_tables_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .CreateTable(lines, t => t
                    .Column("order_id", ColumnType.Int64, nullable: false)
                    .Column("line_no", ColumnType.Int32, nullable: false)
                    .Column("sku", ColumnType.Text)
                    .PrimaryKey("order_id", "line_no")
                    .Unique(skuKey, "order_id", "sku"))
                .CreateTable(people, t => t.Column("id", ColumnType.Int64, nullable: false, primaryKey: true).Column("email", ColumnType.Text))
                .InsertData(lines, ["order_id", "line_no", "sku"], [1L, 1, "a"], [1L, 2, "b"], [2L, 1, "a"])
                .InsertData(people, ["id", "email"], [1L, "ann@example.org"], [2L, "bo@example.org"], [3L, "bo@example.org"])
                .Nodes);
        await db.MigrateAsync([create]);

        var keyPositions = (await ColumnsAsync(db, lines)).Where(c => c.KeyPosition > 0).OrderBy(c => c.KeyPosition).Select(c => c.Name).ToList();
        var composite = keyPositions.SequenceEqual(["order_id", "line_no"]);
        var named = await KindOfAsync(db, lines, skuKey) == CatalogConstraintKind.Unique;
        var pairRefused = await RefusedAsync(db, "9014_unique_pair_", token, b => b.InsertData(lines, ["order_id", "line_no", "sku"], [1L, 2, "z"]));
        var tupleRefused = await RefusedAsync(db, "9015_unique_tuple_", token, b => b.InsertData(lines, ["order_id", "line_no", "sku"], [1L, 3, "a"]));
        var others = await RefusedAsync(db, "9016_unique_other_", token, b => b.InsertData(lines, ["order_id", "line_no", "sku"], [1L, 3, "c"], [3L, 1, "a"])) is false;

        // Two rows of the people table already repeat the e-mail, so the add is refused and nothing changes.
        var repeats = await RefusedAsync(db, "9017_unique_repeats_", token, b => b.AddUniqueConstraint(people, emailKey, "email"));
        var untouched = await KindOfAsync(db, people, emailKey) is null && await CountAsync(db, people) == 3;

        await db.MigrateAsync([Step("9018_unique_fix_", token, db, b => b.DeleteData(people, "id", 3L))]);
        await db.MigrateAsync([Step("9019_unique_add_", token, db, b => b.AddUniqueConstraint(people, emailKey, "email"))]);
        var added = await KindOfAsync(db, people, emailKey) == CatalogConstraintKind.Unique && await CountAsync(db, people) == 2;
        var enforced = await RefusedAsync(db, "9020_unique_dup_", token, b => b.InsertData(people, ["id", "email"], [4L, "bo@example.org"]));

        // The guarded form applied again as a later version finds the name taken and adds nothing.
        await db.MigrateAsync([Step("9021_unique_again_", token, db, b => b.AddUniqueConstraint(people, emailKey, "email", ifNotExists: true))]);
        var again = await KindOfAsync(db, people, emailKey) == CatalogConstraintKind.Unique && await CountAsync(db, people) == 2;

        var ok = composite && named && pairRefused && tupleRefused && others && repeats && untouched && added && enforced && again;
        Console.WriteLine(
            $"17y. unique constraints: composite key in call order {composite}, named UNIQUE found {named}, a repeated pair refused {pairRefused}, "
            + $"a repeated tuple refused {tupleRefused}, other rows taken {others}, an add over repeating rows refused and nothing changed {repeats && untouched}, "
            + $"added after the fix {added}, enforced {enforced}, the guarded add again changed nothing {again}: {(ok ? "ok" : "FAILED")}");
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

    private static async Task<IReadOnlyList<CatalogColumn>> ColumnsAsync(OrmContext db, string table)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        return await db.Provider.CreateCatalog(connection).ColumnsAsync(table);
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
