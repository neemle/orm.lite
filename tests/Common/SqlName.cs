// ORML-511 (ARCH D7): the one place a test quotes a name or a text value into raw SQL (a role name, a password, a
// database name). Pure text, no engine API, so it compiles into every tier through tests/Common. A caller builds the
// statement text with these two helpers and never with a raw concatenation; ORML-514 and ORML-526 reuse it.
namespace Neemle.OrmLite.Tests;

internal static class SqlName
{
    // A PostgreSQL identifier: every double quote is doubled and the whole is wrapped in double quotes.
    internal static string Quote(string identifier)
    {
        Refuse(identifier, nameof(identifier));
        return "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }

    // A PostgreSQL string literal: every single quote is doubled and the whole is wrapped in single quotes.
    // The text never contains a backslash escape, so the helper is exact under standard_conforming_strings=on.
    internal static string Literal(string text)
    {
        Refuse(text, nameof(text));
        return "'" + text.Replace("'", "''") + "'";
    }

    // PostgreSQL text cannot hold a NUL; a value that does is a test defect, never something to pass through.
    private static void Refuse(string? value, string parameter)
    {
        ArgumentNullException.ThrowIfNull(value, parameter);
        if (value.Contains('\0'))
            throw new ArgumentException("A SQL name or literal cannot contain a NUL character.", parameter);
    }
}
