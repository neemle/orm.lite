using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-409 C2 on the Unit tier: the text of the PostgreSQL drift block. The block compares the definition of the stored
// index with the one of a probe index after removing the known prefix of each, by its length, so no function that
// searches the definition for text (replace, regexp_replace) is left in it.
public sealed class PostgresReconcileDriftRenderingTests
{
    private static string Drift(string index, bool unique)
    {
        var reconcile = new ReconcileIndexes([new ReconcileIndex(
            new CreateIndex(index, "docs", NodeList.Of([new ColumnRef("a")]), unique),
            NodeList.Of([new ColumnRef("a")]))]);
        return DdlCompiler.Render([reconcile], PostgresProvider.Instance)
            .Single(statement => statement.StartsWith("DO $drift$", StringComparison.Ordinal));
    }

    private static string Prefix(string head, string variable, string index) =>
        "SELECT concat('" + head + "', quote_ident('ix_a'), "
        + "CASE WHEN ic.relkind = 'I' THEN ' ON ONLY ' ELSE ' ON ' END, "
        + "CASE WHEN n.oid = pg_my_temp_schema() THEN quote_ident('pg_temp') ELSE quote_ident(n.nspname) END, "
        + "'.', quote_ident(t.relname), ' USING ') INTO " + variable
        + " FROM pg_index i JOIN pg_class ic ON ic.oid = i.indexrelid JOIN pg_class t ON t.oid = i.indrelid "
        + "JOIN pg_namespace n ON n.oid = t.relnamespace WHERE i.indexrelid = " + index + "; ";

    private static string Tail(string index, string prefix) =>
        "(CASE WHEN left(pg_get_indexdef(" + index + "), length(" + prefix + ")) = " + prefix
        + " THEN substr(pg_get_indexdef(" + index + "), length(" + prefix + "))"
        + " ELSE pg_get_indexdef(" + index + ") END)";

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    [Fact(DisplayName = "the block removes the catalog-built prefix of each side and compares what is left")]
    public void The_block_compares_the_tails_after_the_prefix()
    {
        var probe = "to_regclass('pg_temp.\"ix_a\"')";

        var text = Drift("ix_a", true);

        Assert.Contains(
            "DECLARE current_index oid; live_prefix text; probe_prefix text; BEGIN", text, StringComparison.Ordinal);
        Assert.Contains(
            Prefix("CREATE UNIQUE INDEX ", "live_prefix", "current_index")
            + Prefix("CREATE UNIQUE INDEX ", "probe_prefix", probe)
            + "IF " + Tail("current_index", "live_prefix") + " <> " + Tail(probe, "probe_prefix")
            + " THEN DROP TABLE pg_temp.\"orm_ix_check\"; EXECUTE 'DROP INDEX ' || current_index::regclass; "
            + "ELSE DROP TABLE pg_temp.\"orm_ix_check\"; END IF; END IF; END IF; END $drift$",
            text,
            StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the prefix names UNIQUE exactly when the declaration is unique, on both sides")]
    [InlineData(true, "CREATE UNIQUE INDEX ")]
    [InlineData(false, "CREATE INDEX ")]
    public void The_prefix_follows_the_declared_uniqueness(bool unique, string head)
    {
        var text = Drift("ix_a", unique);

        Assert.Equal(2, Count(text, "concat('" + head + "', quote_ident("));
        Assert.Equal(2, Count(text, "concat('CREATE "));
    }

    [Fact(DisplayName = "no definition text is searched for: neither replace nor regexp_replace is left")]
    public void No_function_searches_the_definition()
    {
        var text = Drift("ix_a", false);

        Assert.DoesNotContain("replace(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("regexp", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\\\\S", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an index name with a quote is one string literal in the prefix, passed to quote_ident")]
    public void The_index_name_is_a_literal_in_the_prefix()
    {
        var text = Drift("a'b ON x USING y", false);

        Assert.Equal(2, Count(text, "quote_ident('a''b ON x USING y')"));
    }
}
