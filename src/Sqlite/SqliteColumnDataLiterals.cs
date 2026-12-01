namespace Neemle.OrmLite.Sqlite;

// ORML-282: the wording of the refusals of SqliteColumnText and the text it wraps around a column to split what the
// serializer wrote. Named constants only: the rule files write single-token literals.
internal static class SqliteColumnDataLiterals
{
    internal const string ConstraintWithoutClause = "a CONSTRAINT name is not followed by a constraint";

    internal const string OpenParenthesis = "a parenthesis is not closed";

    internal const string CheckWithoutCondition = "a CHECK has no parenthesised condition";

    internal const string CollateWithoutName = "a COLLATE has no name";

    internal const string GeneratedShape = "a GENERATED clause is not GENERATED ALWAYS AS";

    internal const string GeneratedWithoutExpression = "a generated column has no parenthesised expression";

    internal const string ReferencesWithoutTable = "a REFERENCES names no table";

    internal const string UnknownAction = "a referential action is not one SQLite has";

    internal const string DefaultWithoutValue = "a DEFAULT has no value";

    internal const string SignWithoutNumber = "a DEFAULT sign has no number";

    internal const string SignNotNumber = "a DEFAULT sign is not followed by a number";

    internal const string NewDefault = "the new default";

    internal const string NewRule = "the new rule";

    internal const string NotAClause = "'{0}' is not a clause the library edits";

    internal const string NotAValue = "'{0}' does not start a DEFAULT value";

    internal const string Refusal = "the stored definition of {0} cannot be edited safely ({1}): '{2}'. Change the column with a rebuild of your own, or declare it in a form the library writes.";

    internal const string ProbePrefix = "CREATE TABLE t (";

    internal const string ProbeSuffix = ")";

    internal const string CheckReadsColumn = "{0} is read by a CHECK rule of the table, and provider 'sqlite' would keep the rule and read it against the new type, where PostgreSQL refuses the change; drop the rule, change the column, and add the rule again.";

    internal const string CheckUnreadable = "a CHECK rule of the table cannot be read by the library, so it cannot be told whether {0} is read by it; nothing was changed. Drop the rule, change the column, and add the rule again.";

    internal const string Where = "column '{0}' of table '{1}'";
}
