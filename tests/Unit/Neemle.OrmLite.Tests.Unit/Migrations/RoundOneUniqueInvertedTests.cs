using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-411 (ORML-289 section 803 round 1, LIGHT L5): what no provider can build is refused by name before any statement:
// a unique inverted node (the builder cannot express one, the public node can) and the JSON path class over a term that
// reads text. No engine runs: DdlCompiler checks the node and the capabilities, as the planners do for every operation.
public sealed class RoundOneUniqueInvertedTests
{
    private static readonly IndexMethod Json = IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment);

    private static readonly IndexMethod Trigram = IndexMethod.Inverted(InvertedOperatorClass.TrigramText);

    [Fact(DisplayName = "a hand-built unique inverted index is refused before it is rendered on PostgreSQL")]
    public void A_unique_inverted_index_is_refused_before_it_is_rendered_on_postgres()
    {
        var node = new CreateIndex("ix_round_one_unique", "docs", NodeList.Of([new ColumnRef("doc")]), true) { Method = Json };

        var refusal = Assert.Throws<ArgumentException>(() => DdlCompiler.Compile(node, PostgresProvider.Instance));

        Assert.Contains("'ix_round_one_unique'", refusal.Message);
        Assert.Contains("unique", refusal.Message);
    }

    [Fact(DisplayName = "a unique inverted index is refused by name on SQLite too, and inside a reconcile node")]
    public void A_unique_inverted_index_is_refused_on_every_provider_and_in_a_reconcile()
    {
        var node = new CreateIndex("ix_u", "docs", NodeList.Of([new ColumnRef("doc")]), true) { Method = Trigram };
        var reconcile = new ReconcileIndex(node, NodeList.Of([new ColumnRef("doc")]));

        Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(node, SqliteProvider.Instance));
        Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));
        Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(reconcile, PostgresProvider.Instance));
    }

    [Fact(DisplayName = "the JSON path class over a term that reads text is refused by name, in the builder and in a hand-built node, and the trigram class and a plain column are not")]
    public void The_json_path_class_needs_a_json_value()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);
        var keyRead = Assert.Throws<ArgumentException>(() => builder.CreateIndex("ix_k", "docs", Json, IndexTerm.JsonKeyOf("doc", "k")));
        var lowered = Assert.Throws<ArgumentException>(() => builder.CreateIndex("ix_l", "docs", Json, IndexTerm.LowerOf("name")));
        var hand = new CreateIndex("ix_h", "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", "k").ToNode()])) { Method = Json };
        var handRefusal = Assert.Throws<ArgumentException>(() => DdlCompiler.Compile(hand, PostgresProvider.Instance));

        Assert.Contains("'ix_k'", keyRead.Message);
        Assert.Contains("JSON path class", keyRead.Message);
        Assert.Contains("'ix_l'", lowered.Message);
        Assert.Contains("'ix_h'", handRefusal.Message);
        Assert.Empty(builder.Nodes);
        Assert.Single(new MigrationBuilder(PostgresProvider.Instance)
            .CreateIndex("ix_t", "docs", Trigram, IndexTerm.JsonKeyOf("doc", "k")).Render(PostgresProvider.Instance));
        Assert.Single(new MigrationBuilder(PostgresProvider.Instance)
            .CreateIndex("ix_c", "docs", Json, "doc", "other").Render(PostgresProvider.Instance));
    }
}
