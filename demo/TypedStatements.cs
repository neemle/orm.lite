// What this file shows
//   Running a typed statement on a context and inside a unit of work (chapter 17m of the output, between the
//   constraint-violation case and the statement report). A node tree, or a Statement the library compiled, is run
//   without a word of SQL: the delete by predicate and the update below are what a purge or a retention job does.
//
// Library features exercised here
//   OrmContext.ExecuteAsync, ScalarAsync and RowsAsync, and the same three on UnitOfWork, each over a Node and over a
//       Statement (StatementCompiler.Compile, or a Query<T>.Compile... call). None takes text; a RawSql node, a root
//       that is not a data statement and a Statement that the library did not compile for the provider are refused
//       before any command is made.
//   In a unit the statement runs on the unit's connection and transaction, so it is undone when the unit is disposed
//       without a commit. On a context it runs on its own connection.
//   A typed statement runs as it is written: no filter, subscriber or hook of the entity is added (the predicate is the
//       caller's). What it prints: the number of rows each write affected, the rows left inside and after the unit,
//       and the refusal of a RawSql node.

using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;

namespace OrmLiteDemo;

internal static class TypedStatementChapter
{
    public static async Task<bool> RunAsync(OrmContext db)
    {
        var tag = "typed " + Guid.NewGuid().ToString("N") + " ";
        foreach (var (stars, title) in new[] { (1, "one"), (2, "two"), (5, "five") })
            await NoteOrm.InsertAsync(db, new Note { Id = Guid.NewGuid(), Title = tag + title, Body = "", Stars = stars });

        var lowStars = new Where([Titled(tag, 0), new Compare(CompareOp.Less, new ColumnRef("stars"), new Param(1, 3))]);
        var count = new Select([new Call(Fn.Count, [new Star()])], new TableRef("notes"), new Where([Titled(tag, 0)]));

        var raised = await db.ExecuteAsync(new Update(new TableRef("notes"),
            [new Assignment(new ColumnRef("stars"), new Param(0, 4))],
            new Where([new Compare(CompareOp.Equal, new ColumnRef("title"), new Param(1, tag + "five"))])));

        long inside;
        long deletedInUnit;
        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            deletedInUnit = await unit.ExecuteAsync(new Delete(new TableRef("notes"), lowStars));
            inside = await unit.ScalarAsync<long>(count);
        }
        var afterRollback = await db.ScalarAsync<long>(count);

        var purge = NoteOrm.Query(db).Where(n => n.Title.StartsWith(tag) && n.Stars < 3).CompilePurge();
        long purged;
        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            purged = await unit.ExecuteAsync(purge);
            await unit.CommitAsync();
        }
        var left = await db.RowsAsync(new Select([new ColumnRef("title"), new ColumnRef("stars")], new TableRef("notes"),
            new Where([Titled(tag, 0)])), r => (r.GetString(0), r.GetInt32(1)));

        var refused = false;
        try
        {
            _ = db.ExecuteAsync(new RawSql(null, "delete from notes"));
        }
        catch (ArgumentException)
        {
            refused = true;
        }
        await db.ExecuteAsync(new Delete(new TableRef("notes"), new Where([Titled(tag, 0)])));

        Console.WriteLine($"17m. typed statements: update {raised} row(s); in a unit delete {deletedInUnit} leaves {inside}, "
            + $"disposed without a commit {afterRollback} remain; compiled purge {purged} and commit leaves "
            + $"{left.Count} ({string.Join(", ", left.Select(l => l.Item1[tag.Length..] + "=" + l.Item2))}); a RawSql node is refused: {refused}");
        return raised == 1 && deletedInUnit == 2 && inside == 1 && afterRollback == 3 && purged == 2
            && left.Count == 1 && left[0] == (tag + "five", 4) && refused;
    }

    // A title that starts with the tag of this run; the tag holds no LIKE wildcard.
    private static Like Titled(string tag, int ordinal) =>
        new(new ColumnRef("title"), new Param(ordinal, tag + "%"), '\\');
}
