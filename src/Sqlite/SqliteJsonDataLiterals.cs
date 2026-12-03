namespace Neemle.OrmLite.Sqlite;

internal static class SqliteJsonDataLiterals
{
    internal const string EmptyDocument = "{}";

    internal const string ValidityFunction = "json_valid";

    internal const string CheckKeyword = "CHECK";

    // The writer formats of a custom field moment (ORML-311): whole seconds, and 1 to 7 digits of fraction, then the offset.
    internal const string InstantWhole = "yyyy'-'MM'-'dd'T'HH':'mm':'ssK";

    internal const string InstantFraction = "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'FFFFFFFK";
}
