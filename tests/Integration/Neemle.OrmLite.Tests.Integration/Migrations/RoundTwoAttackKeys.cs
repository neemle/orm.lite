// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header.
namespace Neemle.OrmLite.Tests.Integration.Migrations;

// Round two: the attack keys shared by the SQLite and PostgreSQL literal tests. Each is one JSON member name.
internal static class RoundTwoAttackKeys
{
    internal static readonly string[] Keys =
    [
        "a'b",
        "a''b",
        "a\\b",
        "a\\",
        "E'x'",
        "a\\'b",
        "$drift$",
        "100%",
        "a)b",
        "a--b",
        "a;b",
        "a\nb",
        "a\rb",
        "a\tb",
        "a\u2028b",
        "\U0001F600",
        "a.b",
        "$.a",
        "a[0]",
        "a->b",
        "",
        "p IF NOT EXISTS q",
        new string('q', 100000),
        new string('\'', 1000),
    ];

    internal static string Literal(string text) => "'" + text.Replace("'", "''") + "'";
}
