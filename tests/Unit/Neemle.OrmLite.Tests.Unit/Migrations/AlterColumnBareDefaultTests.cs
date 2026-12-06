using System.Globalization;
using System.Text.RegularExpressions;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-399 (delta R2-6, finding L5 of ORML-282): the default of a hand-built AlterColumn may be a BareLit only when its text
// is a plain finite number: an optional sign, ASCII digits with an optional point and digits (or a point and digits), an
// optional exponent, no other character, and a finite double. Everything else is refused by validation and by compilation of
// both providers with one message that names the column and the table and repeats nothing of the text.
public sealed partial class AlterColumnBareDefaultTests
{
    private static readonly ISqlProvider[] Providers = [SqliteProvider.Instance, PostgresProvider.Instance];

    private static AlterColumn Node(string text) => new("t", "c", Default: new BareLit(text));

    // The independent reference: an anchored ASCII pattern (\z, not $, so a trailing line feed does not pass) and a finite
    // double. It never calls the production predicate.
    [GeneratedRegex(@"\A[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)([eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Plain();

    private static bool Reference(string text) =>
        Plain().IsMatch(text)
        && double.IsFinite(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture));

    public static TheoryData<string> Accepted() =>
    [
        "7", "0", "1.5", "1.", ".5", "1E-05", "-2.5E+3", "+.5e-3", "1e308", "1e-400", "007", "79228162514264337593543950335",
        "+7", "-0", "1.e5", new string('9', 300),
    ];

    public static TheoryData<string> Refused() =>
    [
        "NaN", "Infinity", "-Infinity", "+Infinity", "1e400", "-1e400", "1e309", new string('9', 400), "", "-", "+", ".", "e5",
        "1e", "1e+", "1e5.5", "0x10", "1;x", "1,2", "(1)", "1 ", " 1", "1\n", "1\r", "1\t", "1\0", "1\0\0", "1\0x", "\0",
        "\0001", "٣", "１", "1e٣", "1٣", "1 ", "−" + "1", "1_000", "1e5e5", "--1", "+-1", "1..5",
    ];

    [Theory(DisplayName = "a bare default that is a plain finite number is accepted as it stands, by validation of both providers and by PostgreSQL")]
    [MemberData(nameof(Accepted))]
    public void Plain_finite_numbers_pass(string text)
    {
        foreach (var provider in Providers) DdlCompiler.Validate(Node(text), provider);

        var written = Assert.Single(DdlCompiler.Render([Node(text)], PostgresProvider.Instance));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DEFAULT " + text, written);
        Assert.Contains("MigrationRunner", Assert.Throws<NotSupportedException>(
            () => DdlCompiler.Render([Node(text)], SqliteProvider.Instance)).Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a bare default that is not a plain finite number is refused by validation and compilation of both providers, naming the column and the table, without repeating any character of it")]
    [MemberData(nameof(Refused))]
    public void Anything_else_is_refused(string text)
    {
        foreach (var provider in Providers)
        {
            var node = Node(text);
            var refusals = new[]
            {
                Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(node, provider)),
                Assert.Throws<InvalidOperationException>(() => DdlCompiler.Compile(node, provider)),
                Assert.Throws<InvalidOperationException>(() => DdlCompiler.Render([node], provider)),
            };
            foreach (var refusal in refusals)
            {
                Assert.Contains("column 'c' of table 't'", refusal.Message, StringComparison.Ordinal);
                Assert.Contains("not a plain finite number", refusal.Message, StringComparison.Ordinal);
                Assert.All(refusal.Message, c => Assert.True(c is >= ' ' and <= '~', "the message holds a character of the node's text"));
            }
        }
    }

    [Theory(DisplayName = "the refusal of a bare default does not repeat a word of the text")]
    [InlineData("1;SECRETWORD")]
    [InlineData("NaNSECRETWORD")]
    [InlineData("SECRETWORD\0")]
    [InlineData("٣SECRETWORD")]
    [InlineData("1e400SECRETWORD")]
    public void Refusal_does_not_echo_the_text(string text)
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(Node(text), PostgresProvider.Instance));

        Assert.DoesNotContain("SECRETWORD", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the lone surrogate of L6 is one: two code units, the second a high surrogate that no low one "
        + "follows")]
    public void L6_lone_surrogate_data_is_a_lone_surrogate()
    {
        var text = (string)((IEnumerable<object[]>)AlterColumnAttack803Tests.L6LoneSurrogate).Single()[0];

        Assert.Equal(2, text.Length);
        Assert.True(char.IsHighSurrogate(text[1]));
        Assert.False(char.IsSurrogatePair(text, 0));
        Assert.False(text.Contains('\uFFFD', StringComparison.Ordinal));
    }

    public static TheoryData<string> Defective() => new() { "a\0b", "a" + (char)0xD800 + "b", "\0", "SECRETWORD\0" };

    [Theory(DisplayName = "a text default with a NUL or a lone surrogate is refused by both providers by "
        + "StringLit.Value, without repeating the text")]
    [MemberData(nameof(Defective))]
    public void Text_default_defects_are_refused_by_name(string text)
    {
        foreach (var provider in Providers)
        {
            var node = new AlterColumn("t", "c", Default: new StringLit(text));
            foreach (var refusal in new[]
            {
                Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(node, provider)),
                Assert.Throws<ArgumentException>(() => DdlCompiler.Compile(node, provider)),
            })
            {
                Assert.Equal("StringLit.Value", refusal.ParamName);
                Assert.DoesNotContain("SECRETWORD", refusal.Message, StringComparison.Ordinal);
                Assert.DoesNotContain("\0", refusal.Message, StringComparison.Ordinal);
            }
        }
    }

    [Fact(DisplayName = "another default kind keeps its own refusal message, and the BareLit message is not it")]
    public void Other_kinds_keep_their_message()
    {
        var other = Assert.Throws<InvalidOperationException>(
            () => DdlCompiler.Validate(new AlterColumn("t", "c", Default: new RawSql(null, "1; x")), PostgresProvider.Instance));
        var bare = Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(Node("NaN"), PostgresProvider.Instance));

        Assert.Contains("is a RawSql; a default is a typed literal, Defaults.Now or Defaults.EmptyDocument", other.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("not a plain finite number", other.Message, StringComparison.Ordinal);
        Assert.Contains("not a plain finite number", bare.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("is a RawSql", bare.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the typed builder is unchanged: SetDefault(Node) still refuses every BareLit, a typed number is written as a plain finite number")]
    public void Builder_paths_are_unchanged()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);

        Assert.Throws<ArgumentException>(() => builder.AlterColumn("t", "c", c => c.SetDefault(new BareLit("1"))));
        foreach (var typed in new object[] { 0, 7L, -5, 1.5, 1e300, -2.5e-9, 12.34m, 1e-400 })
        {
            var one = new MigrationBuilder(PostgresProvider.Instance);
            one.AlterColumn("t", "c", c => c.SetDefault(typed));
            var node = Assert.IsType<AlterColumn>(Assert.Single(one.Nodes));
            DdlCompiler.Validate(node, PostgresProvider.Instance);
            DdlCompiler.Validate(node, SqliteProvider.Instance);
        }
    }

    // Every string of up to five characters over an alphabet that holds each class the grammar tells apart: digits, the
    // signs, the point, both exponent letters, white space, a line feed, a NUL, a letter, and a non-ASCII digit. 13^0..13^5.
    [Fact(DisplayName = "every string of up to five characters over the tell-apart alphabet is accepted exactly when the independent reference accepts it")]
    public void Enumeration_equals_the_reference()
    {
        char[] alphabet = ['0', '1', '9', '+', '-', '.', 'e', 'E', ' ', '\n', '\0', 'x', '٣'];
        var accepted = 0;
        var refused = 0;
        var buffer = new char[5];
        for (var length = 0; length <= 5; length++)
            Each(alphabet, buffer, length, 0, text =>
            {
                var expected = Reference(text);
                Assert.True(
                    expected == AlterColumnRules.IsTypedDefault(new BareLit(text), true),
                    $"the production predicate and the reference differ on the text of {text.Length} characters: "
                    + string.Join(' ', text.Select(c => ((int)c).ToString("X4", CultureInfo.InvariantCulture))));
                if (expected) accepted++;
                else refused++;
            });

        // The count of the reference itself (402234 strings in all), so an enumeration that stops looking is seen.
        Assert.Equal(3033, accepted);
        Assert.Equal(399201, refused);
    }

    // The public surface agrees with the predicate for every string of up to three characters (validation of one provider).
    [Fact(DisplayName = "validation refuses exactly what the reference refuses, for every string of up to three characters")]
    public void Validation_equals_the_reference()
    {
        char[] alphabet = ['0', '1', '+', '-', '.', 'e', ' ', '\0', 'x', '٣'];
        var buffer = new char[3];
        for (var length = 0; length <= 3; length++)
            Each(alphabet, buffer, length, 0, text =>
            {
                var refusal = Record.Exception(() => DdlCompiler.Validate(Node(text), PostgresProvider.Instance));
                if (Reference(text)) Assert.Null(refusal);
                else Assert.IsType<InvalidOperationException>(refusal);
            });
    }

    private static void Each(char[] alphabet, char[] buffer, int length, int at, Action<string> visit)
    {
        if (at == length)
        {
            visit(new string(buffer, 0, length));
            return;
        }

        foreach (var c in alphabet)
        {
            buffer[at] = c;
            Each(alphabet, buffer, length, at + 1, visit);
        }
    }
}
