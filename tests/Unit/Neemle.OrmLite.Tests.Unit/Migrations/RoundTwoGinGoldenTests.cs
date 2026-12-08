// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header and the Json_key_with_collation case, which moved from the JSON path class (now refused by name for a key read) to the trigram class.
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Round two, dimension H: PostgreSQL text of the inverted index for the combinations docs/migrations.md describes.
public sealed class RoundTwoGinGoldenTests
{
    private static readonly IndexMethod Json = IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment);

    private static readonly IndexMethod Trigram = IndexMethod.Inverted(InvertedOperatorClass.TrigramText);

    private static string Pg(string name, string table, IndexMethod method, params IndexTerm[] terms) =>
        Assert.Single(new MigrationBuilder(PostgresProvider.Instance).CreateIndex(name, table, method, terms[0], terms[1..]).Render(PostgresProvider.Instance));

    [Fact(DisplayName = "a plain column under the JSON path class is the golden text, with no ASC")]
    public void Plain_column_under_json_path()
    {
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin (\"doc\" jsonb_path_ops)",
            Pg("ix", "t", Json, IndexTerm.Asc("doc")));
    }

    [Fact(DisplayName = "a lowered term and a descending term under trigram, class after each term")]
    public void Lowered_and_descending_under_trigram()
    {
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin (lower(\"a\") gin_trgm_ops, \"b\" gin_trgm_ops DESC)",
            Pg("ix", "t", Trigram, IndexTerm.LowerOf("a"), IndexTerm.Desc("b")));
    }

    [Fact(DisplayName = "a JSON key term with a collation writes the collation before the class")]
    // ORML-411: the JSON path class over a key read is refused by name now, so this golden pins the collation order under trigram.
    public void Json_key_with_collation()
    {
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin ((\"doc\" ->> 'k') COLLATE \"C\" gin_trgm_ops)",
            Pg("ix", "t", Trigram, IndexTerm.JsonKeyOf("doc", "k").Collate("C")));
    }

    [Fact(DisplayName = "descending with nulls last and ascending with nulls first are both written for the engine to judge")]
    public void Nulls_placement_is_written()
    {
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin (\"a\" gin_trgm_ops DESC NULLS LAST, \"b\" gin_trgm_ops NULLS FIRST)",
            Pg("ix", "t", Trigram, IndexTerm.Desc("a").NullsLast(), IndexTerm.Asc("b").NullsFirst()));
    }

    [Fact(DisplayName = "a JSON key term under trigram keeps its parentheses and class")]
    public void Json_key_under_trigram()
    {
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" USING gin ((\"doc\" ->> 'k') gin_trgm_ops)",
            Pg("ix", "t", Trigram, IndexTerm.JsonKeyOf("doc", "k")));
    }

    [Fact(DisplayName = "identifiers with a double quote are quote-doubled for the index and the table")]
    public void Odd_identifiers()
    {
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"we\"\"ird\" ON \"t\"\"x\" USING gin (\"a\" jsonb_path_ops)",
            Pg("we\"ird", "t\"x", Json, IndexTerm.Asc("a")));
    }
}
