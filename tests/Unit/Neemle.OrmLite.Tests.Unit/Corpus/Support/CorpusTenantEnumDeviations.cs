namespace Neemle.OrmLite.Tests.Corpus;

// The approved deviations that the enum extreme and order guards (ORML-83) move in the corpus goldens, and the one
// corpus case input that was changed. The texts are read
// from the captured goldens; the capture regenerates the goldens and INDEX.md, and this list only documents what
// moved and why.
internal static class CorpusTenantEnumDeviations
{
    private const string GroupReason =
        "ORML-83: Min, Max and OrderByKey over an enum column are refused by name, because the database would rank "
        + "the stored member names as text; the case grouped by the enum column Status and ordered by that group "
        + "key, so its group key moved to the integer column rank. A change of the corpus case, not of the "
        + "library output: the statement keeps its shape (count, sum, having, order, limit and offset).";

    private const string ConversionReason =
        "A change of the corpus case, not of the library output: the case captured the double 2.7, and (decimal)2.7 "
        + "is runtime dependent (.NET 10 gives 2.7, .NET 11 gives the 28-digit expansion of the binary value), so it "
        + "now captures the exactly representable 2.5. The statement text \"price\" = @p0 is unchanged.";

    private static CorpusIndex.Deviation GroupKey() =>
        new(
            "query-read/group-by-having-and-order-by-aggregate",
            CorpusIndex.DeviationKind.Changed,
            "SELECT \"status\", count(*), COALESCE(SUM(COALESCE(\"views\", 0)), 0) FROM \"corpus_notes\" "
            + "GROUP BY \"status\" HAVING (count(*) > @p0 AND COALESCE(SUM(COALESCE(\"views\", 0)), 0) <= @p1) "
            + "ORDER BY count(*) DESC NULLS LAST, \"status\" ASC NULLS LAST LIMIT 5 OFFSET 10",
            "SELECT \"rank\", count(*), COALESCE(SUM(COALESCE(\"views\", 0)), 0) FROM \"corpus_notes\" "
            + "GROUP BY \"rank\" HAVING (count(*) > @p0 AND COALESCE(SUM(COALESCE(\"views\", 0)), 0) <= @p1) "
            + "ORDER BY count(*) DESC NULLS LAST, \"rank\" ASC NULLS LAST LIMIT 5 OFFSET 10",
            GroupReason);

    private static CorpusIndex.Deviation ClosureDoubleToDecimal() =>
        new(
            "query-read/where-closure-double-to-decimal",
            CorpusIndex.DeviationKind.Changed,
            "[0] Decimal 2.7",
            "[0] Decimal 2.5",
            ConversionReason);

    internal static readonly CorpusIndex.Deviation[] All =
    [
        GroupKey(),
        ClosureDoubleToDecimal(),
    ];
}
