namespace Neemle.OrmLite.Sqlite;

internal static class SqliteScriptDataLiterals
{
    internal const string RefusedScriptOverlap =
        "{0} is a member of a Script after {1}, which changes the {2} that {0} is planned from: a Script is planned in "
        + "full before any of its members runs, so the plan of {0} would describe a state that no longer exists and "
        + "the Script would not leave the database as its members run one by one (indexes, columns and object markers "
        + "would be lost or left stale); nothing was executed. Add each of the two as an operation of its own "
        + "to the migration (the operations of one unit are planned and run in order).";

    internal const string FamilyShape = "tables and columns";

    internal const string FamilyObjects = "indexes, triggers and views";

    internal const string FamilyMarkers = "object markers";

    internal const string FamilyRows = "rows";

    internal const string FamilySequences = "sequences";
}
