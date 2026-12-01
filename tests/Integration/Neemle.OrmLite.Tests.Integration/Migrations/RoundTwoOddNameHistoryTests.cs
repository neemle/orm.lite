// Provenance (ORML-287, FULL, round 2): reviewer-authored, placed unchanged except this header. PASSES on the commit under review (positive evidence:
// the PostgreSQL history guard and the rename resolve the same relation for an odd table name); kept as a regression guard (section 803.6 item 4).
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// RoundTwo, Security: the history guard (to_regclass over the name, inside a DO block) and the rename must resolve the
// same relation for a table whose name carries a backslash, a percent sign, a double quote, a single quote, a dollar
// tag that equals the block tag, and capitals. RowHistoryDdl.Install accepts only [a-z][a-z0-9_]*, so history is
// installed on the plain name "t" and the table is renamed to the odd name with a raw statement, which keeps its two
// history triggers. Literals here are escape strings, so the test does not depend on standard_conforming_strings.
public sealed class RoundTwoOddNameHistoryTests
{
    private const string OddName = "Od\\d%\"q'$rn$Ab";

    private static Node CreateTable(string name) =>
        new CreateTable(name, NodeList.Of(
        [
            new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true),
            new ColumnDef("name", new TypeRef(ColumnType.Text)),
            new ColumnDef("deleted_at", new TypeRef(ColumnType.Timestamp)),
        ]));

    private static Node Install(string table) =>
        RowHistoryDdl.Install([new RowHistoryTable(table, "id", "deleted_at", "", [])]);

    private static Task ApplyAsync(Scratch scratch, params Node[] operations) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, operations);

    // The quoted identifier as PostgreSQL reads it, and the escape-string literal that carries it in SQL text.
    private static string Quoted(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string Literal(string text) =>
        "E'" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "''", StringComparison.Ordinal) + "'";

    private static async Task<long> CountAsync(Scratch scratch, string sql) => long.Parse((await scratch.ScalarAsync(sql))!);

    private static Task<long> TablesNamedAsync(Scratch scratch, string name) =>
        CountAsync(scratch, "SELECT count(*) FROM pg_class WHERE relkind = 'r' AND relname = " + Literal(name));

    private static Task<long> HistoryTriggersAsync(Scratch scratch, string name) => CountAsync(scratch,
        "SELECT count(*) FROM pg_trigger WHERE tgrelid = to_regclass(" + Literal(Quoted(name)) + ")"
        + " AND NOT tgisinternal AND tgname IN ('row_history_u', 'row_history_d')");

    [SkippableFact(DisplayName = "PostgreSQL: a table with an odd name and history is refused, and the guard finds its two triggers under that name")]
    public async Task Odd_name_with_history_is_refused()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await ApplyAsync(scratch, CreateTable("t"), Install("t"));
        await scratch.ExecuteAsync("ALTER TABLE t RENAME TO " + Quoted(OddName));
        Assert.Equal(2, await HistoryTriggersAsync(scratch, OddName));

        var refusal = await Assert.ThrowsAnyAsync<Exception>(() => ApplyAsync(scratch, new RenameTable(OddName, "b")));

        Assert.Contains("row history", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(OddName, refusal.Message, StringComparison.Ordinal);
        Assert.Equal(1, await TablesNamedAsync(scratch, OddName));
        Assert.Equal(0, await TablesNamedAsync(scratch, "b"));
        Assert.Equal(2, await HistoryTriggersAsync(scratch, OddName));
    }

    [SkippableFact(DisplayName = "PostgreSQL: a table with the same odd name and no history renames to a plain name")]
    public async Task Odd_name_without_history_renames()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync("CREATE TABLE " + Quoted(OddName) + " (id integer PRIMARY KEY)");

        await ApplyAsync(scratch, new RenameTable(OddName, "b"));

        Assert.Equal(0, await TablesNamedAsync(scratch, OddName));
        Assert.Equal(1, await TablesNamedAsync(scratch, "b"));
    }
}
