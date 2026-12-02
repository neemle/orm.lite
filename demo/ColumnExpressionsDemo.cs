using System.Data.Common;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

// Chapter 17t: conditions and values written by column NAME, with typed builders and no SQL text. A migration cannot use
// a Query<T> expression (it must not bind to today's entity classes), so ColumnValue and ColumnPredicate build one from
// names: a column, a typed literal (text, number, decimal, flag), lower(), length(), coalesce(), and a JSON key, combined
// with AND, OR, NOT and IN. The same predicate is the filter of a Select and a Delete run with db.ExecuteAsync/RowsAsync,
// and the WHERE of a partial unique index; an IndexCondition converts to one. Text from the caller is a typed literal or a
// quoted name, never syntax: a title that spells a DROP TABLE is only a title that no row has. Both providers decide the
// same rows and print the same line.
internal static class ColumnExpressionsDemo
{
    internal static async Task<bool> RunAsync(OrmContext db)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var table = "colexpr_" + token;
        var index = "uq_colexpr_live_" + token;

        var created = MigrationContribution.Of(
            "9007_colexpr_table_" + token, Reversibility.Irreversible,
            new MigrationBuilder(db.Provider)
                .CreateTable(table, t => t
                    .Column("id", ColumnType.Int64, false, true)
                    .Column("title", ColumnType.Text)
                    .Column("rank", ColumnType.Int32)
                    .DecimalColumn("price", 12, 2)
                    .Column("live", ColumnType.Bool, false))
                .InsertData(table, ["id", "title", "rank", "price", "live"],
                    [1L, "Alpha", 1, 9.50m, true],
                    [2L, "beta", 2, 10.25m, true],
                    [3L, "Gamma", 3, null, false],
                    [4L, "delta", 4, 100.00m, true],
                    [5L, "it's", 5, 0.50m, false])
                .Nodes);
        await db.MigrateAsync([created]);

        var title = ColumnValue.Column("title");
        var rank = ColumnValue.Column("rank");
        var price = ColumnValue.Column("price");

        // A decimal is a typed literal: 9.5 is less than 10.25 as numbers on both providers.
        var dearer = await IdsAsync(db, table, ColumnPredicate.Less(ColumnValue.Decimal(9.5m), price));

        // Combinations: lower() of a title, a list of values, a missing price, NOT.
        var chosen = await IdsAsync(db, table,
            (ColumnPredicate.Equal(ColumnValue.Lower(title), ColumnValue.Text("alpha"))
                | ColumnPredicate.In(rank, ColumnValue.Integer(3), ColumnValue.Integer(4)))
            & !ColumnPredicate.IsNull(price));

        // coalesce() and length(): the first title that is long enough, or "none".
        var longTitle = await IdsAsync(db, table, ColumnPredicate.Greater(ColumnValue.Length(ColumnValue.Coalesce(title, ColumnValue.Text("none"))), ColumnValue.Integer(4)));

        // Text from the caller stays data: a title that spells a statement matches nothing and drops nothing.
        var hostile = await IdsAsync(db, table, ColumnPredicate.Equal(title, ColumnValue.Text("x'; DROP TABLE " + table + "; --")));
        var rowsAfter = await db.ScalarAsync<long>(new Select([new Call(Fn.Count, [new Star()])], new TableRef(table)));

        // An IndexCondition is a predicate: it converts, and the node it makes is the one it always made.
        ColumnPredicate converted = IndexCondition.Of("rank", IndexFilterOp.GreaterOrEqual, 4L);
        var convertedMatches = converted.ToNode().Equals(IndexCondition.Of("rank", IndexFilterOp.GreaterOrEqual, 4L).ToNode())
            && (await IdsAsync(db, table, converted)).SequenceEqual([4L, 5L]);

        // A partial unique index whose filter an IndexCondition cannot say: a live row with a non-empty title is unique.
        var filter = ColumnPredicate.And(
            ColumnPredicate.Equal(ColumnValue.Column("live"), ColumnValue.Bool(true)),
            ColumnPredicate.Greater(ColumnValue.Length(title), ColumnValue.Integer(0)));
        var indexed = MigrationContribution.Of(
            "9008_colexpr_index_" + token, Reversibility.Reversible,
            [new CreateIndex(index, table, NodeList.Of([new ColumnRef("title")]), true, new Where(NodeList.Of([filter.ToNode()])))]);
        await db.MigrateAsync([indexed]);
        var duplicateLive = await TryInsertAsync(db, table, 6, "Alpha", true);
        var duplicateIdle = await TryInsertAsync(db, table, 7, "Alpha", false);
        await MigrationRunner.RevertAsync(db.DataSource, db.Provider, indexed);

        // The same predicate is the filter of a delete: the rows that are not live and cost under 1.
        var removed = await db.ExecuteAsync(new Delete(new TableRef(table), new Where(NodeList.Of([
            (ColumnPredicate.Equal(ColumnValue.Column("live"), ColumnValue.Bool(false))
                & ColumnPredicate.Less(price, ColumnValue.Decimal(1m))).ToNode()]))));
        var left = await IdsAsync(db, table, ColumnPredicate.Always());

        var ok = dearer.SequenceEqual([2L, 4L])
            && chosen.SequenceEqual([1L, 4L])
            && longTitle.SequenceEqual([1L, 3L, 4L])
            && hostile.Count == 0 && rowsAfter == 5
            && convertedMatches
            && !duplicateLive && duplicateIdle
            && removed == 1 && left.SequenceEqual([1L, 2L, 3L, 4L, 7L]);
        Console.WriteLine(
            $"17t. name-based predicates: 9.5 < price finds {Show(dearer)}, (lower(title) = 'alpha' or rank in (3, 4)) and a price finds {Show(chosen)}, "
            + $"a coalesced title longer than 4 characters finds {Show(longTitle)}, a hostile title finds {hostile.Count} and drops nothing ({rowsAfter} rows), "
            + $"a condition converts {convertedMatches}; a unique index over live rows with a title refuses a second live 'Alpha' {!duplicateLive} "
            + $"and accepts an idle one {duplicateIdle}; a delete of idle cheap rows removes {removed}, leaving {Show(left)}: {(ok ? "ok" : "FAILED")}");
        return ok;
    }

    private static string Show(IReadOnlyList<long> ids) => "[" + string.Join(", ", ids) + "]";

    private static async Task<List<long>> IdsAsync(OrmContext db, string table, ColumnPredicate predicate) =>
        await db.RowsAsync(
            new Select([new ColumnRef("id")], new TableRef(table), new Where(NodeList.Of([predicate.ToNode()])),
                new OrderBy([new OrderTerm(new ColumnRef("id"), false)])),
            r => r.GetInt64(0));

    private static async Task<bool> TryInsertAsync(OrmContext db, string table, long id, string title, bool live)
    {
        try
        {
            await using var connection = await db.DataSource.OpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"INSERT INTO {table} (id, title, rank, live) VALUES ({id}, '{title}', {id}, {(live ? "true" : "false")})";
            await command.ExecuteNonQueryAsync();
            return true;
        }
        catch (DbException)
        {
            return false;
        }
    }
}
