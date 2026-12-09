using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Postgres;

public sealed partial class PostgresSerializer
{
    // Every string literal of caller text, the ESCAPE character and a trash branch's entity and table included.
    protected override void WriteTextLiteral(string value) => W.Atom(TextLiteral(value));

    // The one routine that writes a text as a PostgreSQL string literal. A text without a backslash is the plain
    // quote-doubled literal, which means the same whatever standard_conforming_strings is. A text with a backslash is
    // written as an escape string (E'...') with the backslash doubled as well, because with that setting off a
    // backslash in a plain literal starts an escape. Every writer of a name or a nested statement uses it (ORML-441).
    internal static string TextLiteral(string value)
    {
        if (!value.Contains(PostgresDataLiterals.Backslash, StringComparison.Ordinal)) return Quoted(value);
        return PostgresDataLiterals.EscapeMarker + DoubledBackslashes(Quoted(value));
    }

    // The quote is doubled, and the text refused if it is ill-formed, by the one routine that quotes a string literal
    // (SqlWriter.Str), which sees the caller's text and so reports the caller's index (ORML-375); the backslash is
    // doubled here, in the quoted text, because the text is written as an escape string (E'...').
    private static string DoubledBackslashes(string quoted) => quoted
        .Replace(PostgresDataLiterals.Backslash, PostgresDataLiterals.DoubledBackslash, StringComparison.Ordinal);

    private static string Quoted(string value) => new SqlWriter().Str(value).ToString();
}
