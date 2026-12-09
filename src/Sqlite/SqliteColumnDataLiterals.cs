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

    internal const string NotAWord = "a token that is not a word is not a clause the library edits";

    internal const string StaleType = "{0} is stored as a type that is not the {1} the migration states; nothing was changed.";

    internal const string NotAValue = "'{0}' does not start a DEFAULT value";

    internal const string Refusal = "the stored definition of {0} cannot be edited safely ({1}); its text is not repeated here. Change the column with a rebuild of your own, or declare it in a form the library writes.";

    // The escapes of a token value in the Detail of a CHECK, whose words are told apart by a space.
    internal const string Backslash = "\\";

    internal const string EscapedBackslash = "\\\\";

    internal const string Space = " ";

    internal const string EscapedSpace = "\\_";

    internal const string ProbePrefix = "CREATE TABLE t (";

    internal const string ProbeSuffix = ")";

    // ORML-421: the refusal of a type change under stored SQL that reads the column. {0} names the column, {1} the reader.
    internal const string ReadBy = "{0} is read by {1}, and provider 'sqlite' would keep it as stored and read it against the new type, where PostgreSQL refuses the change; drop it, change the column, and create it again.";

    internal const string Unreadable = "{0} cannot be checked against {1}, which the library cannot read, so it cannot be told what it reads; nothing was changed. Drop it, change the column, and create it again.";

    internal const string OwnRule = "a CHECK rule of its own";

    internal const string TableRule = "a CHECK rule of the table";

    internal const string GeneratedReader = "the generated column '{0}'";

    internal const string ForeignKeyOwn = "a foreign key of its own";

    internal const string ForeignKeyOf = "a foreign key of table '{0}'";

    internal const string IndexReader = "the index '{0}'";

    internal const string ViewReader = "the view '{0}'";

    internal const string TriggerReader = "the trigger '{0}'";

    internal const string ViewNaturalReader = "the view '{0}', which holds the word NATURAL and so reads every column of the same name";

    internal const string TriggerNaturalReader = "the trigger '{0}', which holds the word NATURAL and so reads every column of the same name";

    internal const string NaturalWord = "NATURAL";

    internal const string StoredText = "the stored definition of the {0} '{1}'";

    internal const string Where = "column '{0}' of table '{1}'";
}
