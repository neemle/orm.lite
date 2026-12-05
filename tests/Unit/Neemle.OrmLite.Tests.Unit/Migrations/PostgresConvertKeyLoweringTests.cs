using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-433, ORML-426 (design: F9 ADR 7d7cc616) on the Unit tier: the text of the PostgreSQL block that converts a key's
// delete action. The server behaviour is pinned in the Integration tier; here the order inside the block (the table is
// locked before the key is read, in the branch that rewrites only, and read once), what it refuses and that it
// writes the observation's own definition of a plain key.
public sealed class PostgresConvertKeyLoweringTests
{
    private static string Block(string target = "CASCADE") => new PostgresSerializer().Serialize(
        PostgresLowering.Lower(
            ForeignKeyActionDdl.Up("child", "fk", ["a"], "parent", ["id"], target, "NO ACTION"))).Text;

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    private static string Written(object value) =>
        value is string text ? $"'{text}'" : value.ToString()!.ToLowerInvariant();

    private static string Condition() => string.Join(" AND ", PostgresSchemaForeignKeys.PlainTerms.Select(term =>
        (term.Value is string ? $"c.{term.Column}::text" : $"c.{term.Column}") + " = " + Written(term.Value)));

    [Fact(DisplayName = "the table is locked inside the branch that rewrites, before the key is read, which is once")]
    public void The_table_is_locked_before_the_single_read()
    {
        var text = Block();

        var lookup = text.IndexOf("current_action <> 'c' THEN", StringComparison.Ordinal);
        var @lock = text.IndexOf("LOCK TABLE \"child\" IN ACCESS EXCLUSIVE MODE;", StringComparison.Ordinal);
        var read = text.IndexOf("confupdtype", StringComparison.Ordinal);

        Assert.True(lookup > 0 && lookup < @lock && @lock < read, $"order: guard {lookup}, lock {@lock}, read {read}");
        Assert.Equal(1, Count(text, "LOCK TABLE"));
        Assert.Equal(1, Count(text, "confupdtype"));
        Assert.Equal(1, Count(text, "confmatchtype"));
    }

    [Fact(DisplayName = "a key that is not plain or updates to SET DEFAULT is refused before any replacement")]
    public void The_refusals_come_before_the_replacement()
    {
        var text = Block();

        var plain = text.IndexOf("IF NOT plain THEN RAISE EXCEPTION", StringComparison.Ordinal);
        var setDefault = text.IndexOf("IF update_action = 'd' THEN RAISE EXCEPTION", StringComparison.Ordinal);
        var replace = text.IndexOf("IF update_action = 'c' THEN ALTER TABLE", StringComparison.Ordinal);

        Assert.True(
            0 < plain && plain < setDefault && setDefault < replace, $"order: {plain}, {setDefault}, {replace}");
        Assert.Equal(2, Count(text, "', 'fk', 'child'; END IF;"));
        Assert.DoesNotContain("(SELECT c.confupdtype", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the condition of the refusal is the terms of the definition the observation reads rows with")]
    public void The_condition_is_the_observations_definition()
    {
        Assert.Contains(
            "SELECT c.confupdtype::text, " + Condition() + " INTO update_action, plain FROM pg_constraint c",
            Block(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the terms name the columns the foreign-key read selects, in its order and cell by cell")]
    public void The_terms_are_the_cells_of_the_read()
    {
        var selected = string.Join(",", PostgresSchemaForeignKeys.PlainTerms.Select(
            term => "c." + term.Column + (term.Value is string ? "::text" : "")));

        Assert.Contains(selected, PostgresSchemaDataLiterals.ForeignKeys, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a key is plain only when every term holds: the row with any one term flipped is not")]
    public void Every_term_decides()
    {
        object?[] Row(Func<int, object, object> flip)
        {
            object?[] row =
                ["fk", new[] { "a" }, "public", "p", new[] { "id" }, "a", "a", "s", false, false, true, false];
            for (var at = 0; at < PostgresSchemaForeignKeys.PlainTerms.Length; at++)
                row[7 + at] = flip(at, PostgresSchemaForeignKeys.PlainTerms[at].Value);
            return row;
        }
        bool Plain(object?[] row) => Assert.Single(PostgresSchemaForeignKeys.Map([row]).GetKnown()).Actions.Plain;

        Assert.True(Plain(Row((_, value) => value)));
        for (var flipped = 0; flipped < PostgresSchemaForeignKeys.PlainTerms.Length; flipped++)
            Assert.False(Plain(Row((at, value) => at != flipped ? value : value is string ? "f" : !(bool)value)));
    }

    [Fact(DisplayName = "a conversion to SET NULL compares against its own catalog code and refuses the same")]
    public void Another_target_has_the_same_guard()
    {
        var text = Block("SET NULL");

        Assert.Contains("current_action <> 'n' THEN LOCK TABLE", text, StringComparison.Ordinal);
        Assert.Contains("IF NOT plain THEN RAISE EXCEPTION", text, StringComparison.Ordinal);
    }
}
