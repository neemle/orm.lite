// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Round two, Size and Speed (G), Unit tier: the rendered text grows linearly with the key, and a PostgreSQL reconcile of one
// JSON-key term is a fixed number of statements whatever the key length.
public sealed class RoundTwoJsonKeySizeTests
{
    private const int Length = 100000;

    private static ReconcileIndexes Reconcile(string key) => new([new ReconcileIndex(
        new CreateIndex("ix", "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", key).ToNode()])),
        NodeList.Of([new ColumnRef("doc")]))]);

    [Fact(DisplayName = "the PostgreSQL text of a reconcile is linear in the key length, and the reconcile is three statements for any key")]
    public void Reconcile_text_is_linear_and_statement_count_is_fixed()
    {
        foreach (var unit in new[] { 'a', '\'', '\\' })
        {
            var key = new string(unit, Length);
            var text = string.Join("\n", DdlCompiler.Render([Reconcile(key)], PostgresProvider.Instance));

            Assert.True(text.Length <= 10L * Length + 8192, "rendered " + text.Length + " characters for a key of " + Length);
            Assert.Equal(3, DdlCompiler.Compile(Reconcile(key), PostgresProvider.Instance).Count);
        }

        Assert.Equal(3, DdlCompiler.Compile(Reconcile("k"), PostgresProvider.Instance).Count);
    }

    [Fact(DisplayName = "the SQLite text of one JSON-key index is linear in the key length")]
    public void Sqlite_index_text_is_linear_in_the_key()
    {
        foreach (var unit in new[] { 'a', '\'', '\\' })
        {
            var key = new string(unit, Length);
            var text = Assert.Single(new MigrationBuilder(SqliteProvider.Instance)
                .CreateIndex("ix", "docs", IndexTerm.JsonKeyOf("doc", key)).Render(SqliteProvider.Instance));

            Assert.True(text.Length <= 3L * Length + 4096, "rendered " + text.Length + " characters for a key of " + Length);
        }
    }
}
