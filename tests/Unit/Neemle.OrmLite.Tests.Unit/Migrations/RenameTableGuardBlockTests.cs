using System.Text.RegularExpressions;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-387 (F3 ADR, D3), the text of the PostgreSQL rename block, read and not run (the engine behaviour is pinned by
// Integration/Migrations/RenameTableTests and the SecondOpinion* tests). One block, in this order: the kind of the
// source (refused unless a table or a partitioned table), the table lock, the same-object check after the lock, the
// history check against the locked object, the rename. Every catalogue name of the block is written
// pg_catalog-qualified, so a relation or a function of the same name earlier on the search path cannot stand in for
// it.
public sealed class RenameTableGuardBlockTests
{
    private static string Block(string from, string to) =>
        Assert.Single(
            new MigrationBuilder(PostgresProvider.Instance).RenameTable(from, to).Render(PostgresProvider.Instance));

    private static int At(string text, string part, int from = 0)
    {
        var index = text.IndexOf(part, from, StringComparison.Ordinal);
        Assert.True(index >= 0, "the block holds no '" + part + "' after position " + from + ": " + text);
        return index;
    }

    [Fact(DisplayName = "the rename block reads the kind, refuses a non-table, locks, re-checks the object, checks "
        + "history, then renames")]
    public void The_steps_run_in_the_adr_order()
    {
        var text = Block("a", "b");

        var kind = At(text, "relkind");
        var refuseKind = At(text, "RAISE EXCEPTION", kind);
        var lockAt = At(text, "LOCK TABLE ONLY \"a\" IN ACCESS EXCLUSIVE MODE", refuseKind);
        var sameObject = At(text, "RAISE EXCEPTION", lockAt);
        var history = At(text, "pg_catalog.pg_trigger", sameObject);
        var refuseHistory = At(text, "RAISE EXCEPTION", history);
        var rename = At(text, "ALTER TABLE \"a\" RENAME TO \"b\"", refuseHistory);
        Assert.StartsWith("DO $", text, StringComparison.Ordinal);
        Assert.InRange(rename, refuseHistory + 1, text.Length);
        Assert.Equal(3, Regex.Matches(text, "RAISE EXCEPTION").Count);
        Assert.Single(Regex.Matches(text, "LOCK TABLE"));
        Assert.Single(Regex.Matches(text, "ALTER TABLE"));
    }

    [Fact(DisplayName = "the rename block lets only a table (r) and a partitioned table (p) through the kind check")]
    public void Only_tables_pass_the_kind_check()
    {
        var text = Block("a", "b");

        Assert.Contains("'r'", text, StringComparison.Ordinal);
        Assert.Contains("'p'", text, StringComparison.Ordinal);
        Assert.Contains("RenameTable renames tables only", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the history check reads the triggers of the object that was locked, by its oid, not by a "
        + "name looked up again")]
    public void History_is_read_by_the_locked_oid()
    {
        var text = Block("a", "b");

        var history = At(text, "pg_catalog.pg_trigger");
        var end = text.IndexOf("RAISE EXCEPTION", history, StringComparison.Ordinal);
        var where = text.Substring(history, end - history);
        Assert.DoesNotContain("to_regclass", where, StringComparison.Ordinal);
        Assert.Contains("g.tgrelid = ", where, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "every catalogue relation and function in the rename block is pg_catalog-qualified")]
    [InlineData("a", "b")]
    [InlineData("MiX.ed%\"'\\$rn$", "moved")]
    public void The_catalogue_is_qualified(string from, string to)
    {
        var text = Block(from, to);

        var unqualified = Regex.Matches(
            text, @"(?<!pg_catalog\.)\b(pg_trigger|pg_class|pg_namespace|to_regclass|obj_description)\b");
        Assert.Empty(unqualified);
        Assert.Contains("pg_catalog.pg_class", text, StringComparison.Ordinal);
        Assert.Contains("pg_catalog.to_regclass", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a missing source is not refused by the library: nothing before the lock reads it as "
        + "absent, so the lock carries the engine's own error")]
    public void A_missing_source_is_left_to_the_engine()
    {
        var text = Block("a", "b");

        var beforeTheLock = text[..At(text, "LOCK TABLE")];
        Assert.DoesNotContain("IS NULL", beforeTheLock, StringComparison.Ordinal);
        Assert.DoesNotContain("does not exist", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the names reach the RAISE as arguments and the lock as a quoted identifier, so a name "
        + "with a percent sign, a quote or a dollar tag changes nothing")]
    public void Odd_names_are_quoted_not_spliced()
    {
        var text = Block("100%\"it's\"$rn$", "b");

        Assert.Contains(
            "LOCK TABLE ONLY \"100%\"\"it's\"\"$rn$\" IN ACCESS EXCLUSIVE MODE", text, StringComparison.Ordinal);
        Assert.Contains("'100%\"it''s\"$rn$'", text, StringComparison.Ordinal);
        var shape = Regex.Match(text, @"\ADO \$([^$]*)\$ (.*) END \$\1\$\z", RegexOptions.Singleline);
        Assert.True(shape.Success, text);
        Assert.DoesNotContain("$" + shape.Groups[1].Value + "$", shape.Groups[2].Value, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the derived Down of a rename is the reverse rename and runs the same block")]
    public void The_derived_down_runs_the_same_block()
    {
        var down = Assert.Single(MigrationOps.DeriveDown([new RenameTable("a", "b")])!);

        Assert.Equal(Block("b", "a"), Assert.Single(DdlCompiler.Render([down], PostgresProvider.Instance)));
    }

    private static string Quoted(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    // Provenance (ORML-387, FULL, round 1): reviewer-proposed, adopted as written except the name of the helper.
    [Theory(DisplayName = "the rename block locks only the renamed relation (LOCK TABLE ONLY), not its partitions or "
        + "children")]
    [InlineData("a")]
    [InlineData("Mi\"x%'\\$rn$")]
    public void The_lock_is_ONLY_the_renamed_relation(string from)
    {
        var text = Block(from, from + "_2");

        var expected = "LOCK TABLE ONLY " + Quoted(from) + " IN ACCESS EXCLUSIVE MODE";
        Assert.Contains(expected, text, StringComparison.Ordinal);
        foreach (Match lockStatement in Regex.Matches(text, "LOCK TABLE [^;]*;"))
            Assert.StartsWith("LOCK TABLE ONLY ", lockStatement.Value, StringComparison.Ordinal);
    }

    // Provenance (ORML-387, FULL, round 1): reviewer-proposed (F3-R4), verbatim. Kills the mutant that drops the
    // partitioned-table arm.
    [Fact(DisplayName = "the kind check admits a table and a partitioned table, and refuses every other kind")]
    public void The_kind_check_admits_both_table_kinds()
    {
        var text = Block("a", "b");

        var guard = text[..At(text, "RAISE EXCEPTION")];
        Assert.Equal(2, Regex.Matches(guard, @"found_kind\s*<>\s*'(r|p)'").Count);
    }
}
