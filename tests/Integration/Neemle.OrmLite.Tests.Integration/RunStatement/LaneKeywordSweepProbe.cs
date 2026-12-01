// LANE PROBE of the section 803 lane (ORML-290, FULL, round 2): executed, never admitted, never committed to the item.
// Sweeps every keyword of the engine through the bare-name slots the guard lets through and reports each word whose outcome
// differs from the outcome of a safe name in the same slot (a keyword the parser reads as grammar), and each reserved word
// of PostgreSQL that the guard did not refuse. The test fails on purpose when it has something to report.
using System.Data.Common;
using System.Text;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

public sealed class LaneKeywordSweepProbe
{
    private const string Safe = "zzq";

    private static readonly string[] SqliteWords = ("ABORT ACTION ADD AFTER ALL ALTER ALWAYS ANALYZE AND AS ASC ATTACH AUTOINCREMENT BEFORE BEGIN BETWEEN BY CASCADE CASE CAST CHECK "
        + "COLLATE COLUMN COMMIT CONFLICT CONSTRAINT CREATE CROSS CURRENT CURRENT_DATE CURRENT_TIME CURRENT_TIMESTAMP DATABASE DEFAULT DEFERRABLE DEFERRED DELETE DESC "
        + "DETACH DISTINCT DO DROP EACH ELSE END ESCAPE EXCEPT EXCLUDE EXCLUSIVE EXISTS EXPLAIN FAIL FILTER FIRST FOLLOWING FOR FOREIGN FROM FULL GENERATED GLOB GROUP GROUPS "
        + "HAVING IF IGNORE IMMEDIATE IN INDEX INDEXED INITIALLY INNER INSERT INSTEAD INTERSECT INTO IS ISNULL JOIN KEY LAST LEFT LIKE LIMIT MATCH MATERIALIZED NATURAL NO NOT "
        + "NOTHING NOTNULL NULL NULLS OF OFFSET ON OR ORDER OTHERS OUTER OVER PARTITION PLAN PRAGMA PRECEDING PRIMARY QUERY RAISE RANGE RECURSIVE REFERENCES REGEXP REINDEX "
        + "RELEASE RENAME REPLACE RESTRICT RETURNING RIGHT ROLLBACK ROW ROWS SAVEPOINT SELECT SET TABLE TEMP TEMPORARY THEN TIES TO TRANSACTION TRIGGER UNBOUNDED UNION UNIQUE "
        + "UPDATE USING VACUUM VALUES VIEW VIRTUAL WHEN WHERE WINDOW WITH WITHOUT TRUE FALSE ROWID OID").ToLowerInvariant().Split(' ');

    private static NodeList Never => [new Compare(CompareOp.Equal, new IntLit(1), new IntLit(0))];

    private static readonly (string Name, bool Write, Func<string, Node> Build)[] Slots =
    [
        ("alias-ref", false, w => new Select([new AliasRef(w)], new TableRef("rs_items"))),
        ("column-bare", false, w => new Select([new ColumnRef(w, null, true)], new TableRef("rs_items"))),
        ("table-bare", false, w => new Select([new IntLit(1)], new TableRef(w, null, true))),
        ("alias-from", false, w => new Select([new IntLit(1)], new TableRef("rs_items", w))),
        ("alias-inner-join", false, w => new Select([new IntLit(1)], new TableRef("rs_items", "a"),
            Joins: [new InnerJoin(new TableRef("rs_items", w), new BoolLit(true))])),
        ("alias-left-join", false, w => new Select([new IntLit(1)], new TableRef("rs_items", "a"),
            Joins: [new LeftJoin(new TableRef("rs_items", w), new BoolLit(true))])),
        ("alias-update", true, w => new Update(new TableRef("rs_items", w), [new Assignment(new ColumnRef("rank"), new IntLit(1))], new Where(Never))),
        ("alias-delete", true, w => new Delete(new TableRef("rs_items", w), new Where(Never))),
        ("table-update", true, w => new Update(new TableRef(w, null, true), [new Assignment(new ColumnRef("rank"), new IntLit(1))], new Where(Never))),
        ("table-delete", true, w => new Delete(new TableRef(w, null, true), new Where(Never))),
        ("table-insert", true, w => new Insert(new TableRef(w, null, true), [new ColumnRef("id")], [new ValuesRow([new IntLit(1)])])),
        ("order-alias", false, w => new Select([new IntLit(1)], new TableRef("rs_items"), OrderBy: new OrderBy([new OrderTerm(new AliasRef(w), false)]))),
        ("where-alias", false, w => new Select([new IntLit(1)], new TableRef("rs_items"), new Where([new Compare(CompareOp.Equal, new AliasRef(w), new IntLit(1))]))),
        ("owner-alias", false, w => new Select([new ColumnRef("id", new AliasRef(w))], new TableRef("rs_items", Safe))),
        ("star-qualifier", false, w => new Select([new Star(w)], new TableRef("rs_items"))),
    ];

    [SkippableFact]
    public Task Postgres() => Sweep("postgres");

    [Fact]
    public Task Sqlite() => Sweep("sqlite");

    private static async Task Sweep(string engine)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        var words = new List<(string Word, string Category)>();
        if (engine == "postgres")
        {
            await using var connection = run.Raw();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "select word, catcode from pg_get_keywords()";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) words.Add((reader.GetString(0), reader.GetString(1)));
        }
        else words.AddRange(SqliteWords.Select(w => (w, "?")));

        var report = new StringBuilder();
        var baseline = new Dictionary<string, string>();
        foreach (var slot in Slots) baseline[slot.Name] = await Outcome(run, slot.Write, slot.Build(Safe));
        report.AppendLine("engine " + engine + ", words " + words.Count);
        foreach (var slot in Slots) report.AppendLine("baseline " + slot.Name + " = " + baseline[slot.Name]);

        foreach (var (word, category) in words)
        foreach (var slot in Slots)
        {
            var outcome = await Outcome(run, slot.Write, slot.Build(word));
            var plain = word.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');
            if (outcome == "REFUSED") continue;
            if (outcome != baseline[slot.Name])
                report.AppendLine("DIFF " + slot.Name + " " + word + " [" + category + "] " + outcome + " (safe name: " + baseline[slot.Name] + ")");
            else if (category is "R" or "T")
                report.AppendLine("RESERVED-NOT-REFUSED " + slot.Name + " " + word + " [" + category + "] same outcome as a safe name: " + outcome);
            _ = plain;
        }

        var text = report.ToString();
        Assert.Fail(text.Length > 60000 ? text[..60000] : text);
    }

    private static async Task<string> Outcome(RunDatabase run, bool write, Node tree)
    {
        try
        {
            if (write) await run.Db.ExecuteAsync(tree);
            else await run.Db.RowsAsync(tree, r => 0);
            return "OK";
        }
        catch (ArgumentException)
        {
            return "REFUSED";
        }
        catch (DbException e)
        {
            return "DB:" + (e.SqlState ?? e.ErrorCode.ToString());
        }
        catch (Exception e)
        {
            return e.GetType().Name + ":" + e.Message.Split('\n')[0];
        }
    }
}
