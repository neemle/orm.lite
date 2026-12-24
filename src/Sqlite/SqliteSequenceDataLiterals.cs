namespace Neemle.OrmLite.Sqlite;

internal static class SqliteSequenceDataLiterals
{
    internal const string Advance =
        "UPDATE \"orm_sequences\" SET \"last\" = coalesce(\"last\", \"start\") + \"increment\" * (";

    internal const string ByName = "- (\"last\" IS NULL)) WHERE \"name\" =";

    internal const string RisingSteps = "AND ((\"increment\" > 0 AND (";

    internal const string RisingStart =
        "- (\"last\" IS NULL)) <= 9223372036854775807 / \"increment\" AND coalesce(\"last\", \"start\") <= "
        + "9223372036854775807 - \"increment\" * (";

    internal const string FallingSteps = "- (\"last\" IS NULL))) OR (\"increment\" < 0 AND (";

    internal const string FallingStart =
        "- (\"last\" IS NULL)) <= -9223372036854775808 / \"increment\" AND coalesce(\"last\", \"start\") >= "
        + "-9223372036854775808 - \"increment\" * (";

    internal const string Reserved = "- (\"last\" IS NULL)))) RETURNING \"last\", \"increment\"";
}
