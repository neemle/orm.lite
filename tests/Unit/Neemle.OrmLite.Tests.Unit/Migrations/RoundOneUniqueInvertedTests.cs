// Provenance (ORML-289, FULL, round 1): reviewer-authored, placed unchanged except this header, the Skip constant with its use.
// HELD (section 803.8) and allow-listed in tests/unit-allowlist.txt: a hand-built unique inverted CreateIndex is not refused by name on PostgreSQL (recorded design, owner or TL decision owed); ORML-411 owes the fix or the decision.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Round one, LIGHT item L5 on the Unit tier: the public CreateIndex node accepts Unique together with an inverted method,
// which the builder cannot express. No engine runs: DdlCompiler only checks capabilities and renders the statement.
public sealed class RoundOneUniqueInvertedTests
{
    private const string Held = "HELD (section 803.8): ORML-411 owes the fix or the decision (ORML-289 FULL round 1).";

    [Fact(DisplayName = "a hand-built unique inverted index is refused before it is rendered on PostgreSQL", Skip = Held)]
    public void A_unique_inverted_index_is_refused_before_it_is_rendered_on_postgres()
    {
        var node = new CreateIndex("ix_round_one_unique", "docs", NodeList.Of([new ColumnRef("doc")]), true)
        {
            Method = IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment),
        };

        var refusal = Record.Exception(() => DdlCompiler.Compile(node, PostgresProvider.Instance));

        Assert.NotNull(refusal);
    }
}
