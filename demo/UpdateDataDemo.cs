using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17w: change or remove the rows of a table by a condition, in a migration, with no SQL text. UpdateData sets columns
// from typed terms (a literal, lower(), another column) for the rows a ColumnPredicate is true for, and DeleteDataWhere(table,
// where) removes them; each is one statement of the migration's unit. The condition is required: there is no overload without
// it, and touching every row is the explicit ColumnPredicate.Always(). A row for which the condition is NULL is left alone
// (the row with no stars below), and the right-hand sides read the row as it was, so two columns swap. A table the library
// keeps for itself is refused by name before any statement runs, and a hostile title is only data. The counts are the rows each
// condition matched, read before the migration runs; both providers print the same line.
internal static class UpdateDataDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var table = "updata_" + token;

        await db.MigrateAsync([MigrationContribution.Of(
            "9013_updata_table_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .CreateTable(table, t => t
                    .Column("id", ColumnType.Int64, false, true)
                    .Column("title", ColumnType.Text)
                    .Column("status", ColumnType.Text)
                    .Column("stars", ColumnType.Int32)
                    .Column("a", ColumnType.Int32)
                    .Column("b", ColumnType.Int32))
                .InsertData(table, ["id", "title", "status", "stars", "a", "b"],
                    [1L, "Alpha", "done", 5, 1, 10],
                    [2L, "BETA", "done", null, 2, 20],
                    [3L, "Gamma", "open", 3, 3, 30],
                    [4L, "DELTA", "done", 1, 4, 40],
                    [5L, "Epsilon", "open", null, 5, 50])
                .Nodes)]);

        var status = ColumnValue.Column("status");
        var stars = ColumnValue.Column("stars");
        var title = ColumnValue.Column("title");

        // The rows a finished note with stars matches: the row with no stars is NULL for "stars is not null", so it is left alone.
        var finished = ColumnPredicate.And(
            ColumnPredicate.Equal(status, ColumnValue.Text("done")), ColumnPredicate.IsNotNull(stars));
        var willChange = await IdsAsync(db, table, finished);
        await db.MigrateAsync([MigrationContribution.Of(
            "9014_updata_archive_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .UpdateData(table, [ColumnAssignment.Set("status", ColumnValue.Text("archived")), ColumnAssignment.Set("title", ColumnValue.Lower(title))], finished)
                .Nodes)]);
        var archived = await IdsAsync(db, table, ColumnPredicate.Equal(status, ColumnValue.Text("archived")));
        var lowered = await IdsAsync(db, table, ColumnPredicate.Equal(title, ColumnValue.Text("delta")));
        var untouched = await IdsAsync(db, table, ColumnPredicate.And(
            ColumnPredicate.Equal(status, ColumnValue.Text("done")), ColumnPredicate.Equal(title, ColumnValue.Text("BETA"))));

        // The right-hand sides read the row as it was: a and b swap for one row.
        await db.MigrateAsync([MigrationContribution.Of(
            "9015_updata_swap_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .UpdateData(table, [ColumnAssignment.Set("a", ColumnValue.Column("b")), ColumnAssignment.Set("b", ColumnValue.Column("a"))],
                    ColumnPredicate.Equal(ColumnValue.Column("id"), ColumnValue.Integer(3)))
                .Nodes)]);
        var swapped = await IdsAsync(db, table, ColumnPredicate.And(
            ColumnPredicate.Equal(ColumnValue.Column("a"), ColumnValue.Integer(30)), ColumnPredicate.Equal(ColumnValue.Column("b"), ColumnValue.Integer(3))));

        // A delete by predicate: the open notes with no stars.
        var emptyOpen = ColumnPredicate.And(ColumnPredicate.Equal(status, ColumnValue.Text("open")), ColumnPredicate.IsNull(stars));
        var willDelete = await IdsAsync(db, table, emptyOpen);
        await db.MigrateAsync([MigrationContribution.Of(
            "9016_updata_delete_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider).DeleteDataWhere(table, emptyOpen).Nodes)]);
        var left = await IdsAsync(db, table, ColumnPredicate.Always());

        // Every row is touched only on purpose, with Always().
        var all = await IdsAsync(db, table, ColumnPredicate.Always());
        await db.MigrateAsync([MigrationContribution.Of(
            "9017_updata_all_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider).UpdateData(table, [ColumnAssignment.Set("stars", ColumnValue.Integer(0))], ColumnPredicate.Always()).Nodes)]);
        var zeroed = await IdsAsync(db, table, ColumnPredicate.Equal(stars, ColumnValue.Integer(0)));

        // A forgotten filter cannot be written: the call is refused by the name of the argument, and nothing is recorded.
        var builder = new MigrationBuilder(db.Provider);
        var forgotten = Refused<ArgumentNullException>(() => builder.UpdateData(table, [ColumnAssignment.Set("stars", ColumnValue.Integer(0))], null!), "where")
            && Refused<ArgumentNullException>(() => builder.DeleteDataWhere(table, (ColumnPredicate)null!), "where")
            && builder.Nodes.Count == 0;

        // A table the library keeps for itself is refused by name before any statement of the migration runs.
        var owned = false;
        try
        {
            await db.MigrateAsync([MigrationContribution.Of(
                "9018_updata_owned_" + token, Reversibility.Irreversible,
                new MigrationBuilder(db.Provider).DeleteDataWhere("schema_migrations", ColumnPredicate.Always())
                    .Nodes)]);
        }
        catch (LibraryOwnedObjectException refusal)
        {
            owned = refusal.Name == "schema_migrations";
        }

        // Text from the caller stays data: a title that spells a statement is stored as written and drops nothing.
        const string Hostile = "x'; DROP TABLE updata; --";
        await db.MigrateAsync([MigrationContribution.Of(
            "9019_updata_hostile_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .UpdateData(table, [ColumnAssignment.Set("title", ColumnValue.Text(Hostile))], ColumnPredicate.Equal(ColumnValue.Column("id"), ColumnValue.Integer(1)))
                .Nodes)]);
        var hostile = await IdsAsync(db, table, ColumnPredicate.Equal(title, ColumnValue.Text(Hostile)));

        var ok = willChange.SequenceEqual([1L, 4L]) && archived.SequenceEqual([1L, 4L]) && lowered.SequenceEqual([4L]) && untouched.SequenceEqual([2L])
            && swapped.SequenceEqual([3L])
            && willDelete.SequenceEqual([5L]) && left.SequenceEqual([1L, 2L, 3L, 4L])
            && zeroed.SequenceEqual(all)
            && forgotten && owned && hostile.SequenceEqual([1L]);
        Console.WriteLine(
            $"17w. set-based data: UpdateData archived {willChange.Count} finished notes with stars and left the one with none ({untouched.Count}), "
            + $"a and b swapped for {swapped.Count} row, DeleteDataWhere removed {willDelete.Count} open note with no stars leaving {left.Count}, "
            + $"Always() set stars on all {zeroed.Count}; a forgotten filter refused {forgotten}, a library table refused {owned}, "
            + $"a hostile title stored as data {hostile.Count == 1}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static bool Refused<T>(Action call, string parameter) where T : ArgumentException
    {
        try
        {
            call();
            return false;
        }
        catch (T refusal)
        {
            return refusal.ParamName == parameter;
        }
    }

    private static async Task<List<long>> IdsAsync(OrmContext db, string table, ColumnPredicate predicate) =>
        await db.RowsAsync(
            new Select([new ColumnRef("id")], new TableRef(table), new Where(NodeList.Of([predicate.ToNode()])),
                new OrderBy([new OrderTerm(new ColumnRef("id"), false)])),
            r => r.GetInt64(0));
}
