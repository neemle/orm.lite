// Provenance (ORML-287, FULL, round 2): reviewer-authored, placed unchanged except this header. PASSES on the commit under review; kept as a
// regression guard (section 803.6 item 4).
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// RoundTwo, Security: the rename must resolve the relation for a table whose name carries a backslash, a percent sign, a
// double quote, a single quote, a dollar tag that equals the block tag, and capitals. Literals here are escape strings,
// so the test does not depend on standard_conforming_strings.
public sealed class RoundTwoOddNameHistoryTests
{
    private const string OddName = "Od\\d%\"q'$rn$Ab";

    private static Task ApplyAsync(Scratch scratch, params Node[] operations) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, operations);

    // The quoted identifier as PostgreSQL reads it, and the escape-string literal that carries it in SQL text.
    private static string Quoted(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string Literal(string text) =>
        "E'" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "''", StringComparison.Ordinal) + "'";

    private static async Task<long> CountAsync(Scratch scratch, string sql) => long.Parse((await scratch.ScalarAsync(sql))!);

    private static Task<long> TablesNamedAsync(Scratch scratch, string name) =>
        CountAsync(scratch, "SELECT count(*) FROM pg_class WHERE relkind = 'r' AND relname = " + Literal(name));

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
