using System.Globalization;
using System.Text.RegularExpressions;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-399 (delta R2-6, finding L5 of ORML-282): the default of a hand-built AlterColumn may be a BareLit only when
// its text is a plain finite number: an optional sign, ASCII digits with an optional point and digits (or a point and
// digits), an optional exponent, no other character, and a finite double. Everything else is refused by validation and
// by compilation of both providers with one message that names the column and the table and repeats nothing of it.
public sealed partial class AlterColumnBareDefaultTests
{
    private static readonly ISqlProvider[] Providers = [SqliteProvider.Instance, PostgresProvider.Instance];

    private static AlterColumn Node(string text) => new("t", "c", Default: new BareLit(text));

    // The independent reference: an anchored ASCII pattern (\z, not $, so a trailing line feed does not pass) and a
    // finite double. It never calls the production predicate.
    [GeneratedRegex(@"\A[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)([eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Plain();

    private static bool Reference(string text) =>
        Plain().IsMatch(text)
        && double.IsFinite(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture));

    public static TheoryData<string> Accepted() =>
    [
        "7", "0", "1.5", "1.", ".5", "1E-05", "-2.5E+3", "+.5e-3", "1e308", "1e-400", "007",
        "79228162514264337593543950335", "+7", "-0", "1.e5", new string('9', 300),
    ];

    public static TheoryData<string> Refused() =>
    [
        "NaN", "Infinity", "-Infinity", "+Infinity", "1e400", "-1e400", "1e309", new string('9', 400),
        "", "-", "+", ".", "e5", "1e", "1e+", "1e5.5", "0x10", "1;x", "1,2", "(1)", "1 ", " 1",
        "1\n", "1\r", "1\t", "1\0", "1\0\0", "1\0x", "\0", "\0001",
        "\u0663", "\uFF11", "1e\u0663", "1\u0663", "1\u00A0", "\u2212" + "1",
        "1_000", "1e5e5", "--1", "+-1", "1..5",
    ];

    [Theory(DisplayName = "a bare default that is a plain finite number is accepted as it stands, by validation of "
        + "both providers and by PostgreSQL")]
    [MemberData(nameof(Accepted))]
    public void Plain_finite_numbers_pass(string text)
    {
        foreach (var provider in Providers) DdlCompiler.Validate(Node(text), provider);

        var written = Assert.Single(DdlCompiler.Render([Node(text)], PostgresProvider.Instance));
        Assert.Equal("ALTER TABLE \"t\" ALTER COLUMN \"c\" SET DEFAULT " + text, written);
        Assert.Contains("MigrationRunner", Assert.Throws<NotSupportedException>(
            () => DdlCompiler.Render([Node(text)], SqliteProvider.Instance)).Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a bare default that is not a plain finite number is refused by validation and compilation "
        + "of both providers, naming the column and the table, without repeating any character of it")]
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
                Assert.All(
                    refusal.Message,
                    c => Assert.True(c is >= ' ' and <= '~', "the message holds a character of the node's text"));
            }
        }
    }

    [Theory(DisplayName = "the refusal of a bare default does not repeat a word of the text")]
    [InlineData("1;SECRETWORD")]
    [InlineData("NaNSECRETWORD")]
    [InlineData("SECRETWORD\0")]
    [InlineData("\u0663SECRETWORD")]
    [InlineData("1e400SECRETWORD")]
    public void Refusal_does_not_echo_the_text(string text)
    {
        var refusal = Assert.Throws<InvalidOperationException>(
            () => DdlCompiler.Validate(Node(text), PostgresProvider.Instance));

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
    }

    public static TheoryData<string> Defective() =>
        new() { "a\0b", "a" + (char)0xD800 + "b", "\0", "SECRETWORD\0" };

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
        var raw = new AlterColumn("t", "c", Default: new RawSql(null, "1; x"));
        var other = Assert.Throws<InvalidOperationException>(
            () => DdlCompiler.Validate(raw, PostgresProvider.Instance));
        var bare = Assert.Throws<InvalidOperationException>(
            () => DdlCompiler.Validate(Node("NaN"), PostgresProvider.Instance));

        Assert.Contains(
            "is a RawSql; a default is a typed literal, Defaults.Now or Defaults.EmptyDocument",
            other.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("not a plain finite number", other.Message, StringComparison.Ordinal);
        Assert.Contains("not a plain finite number", bare.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("is a RawSql", bare.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the typed builder is unchanged: SetDefault(Node) still refuses every BareLit, and a typed "
        + "number it takes passes validation")]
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

    [Fact(DisplayName = "a typed number given to SetDefault(object) is plain finite text; PostgreSQL writes it bare, "
        + "SQLite writes a decimal as its exact quoted text and any other number bare, a non-finite one is refused")]
    public async Task Typed_numbers_are_written_by_each_provider()
    {
        static string Pg(object value)
        {
            var builder = new MigrationBuilder(PostgresProvider.Instance);
            builder.AlterColumn("t", "c", c => c.SetDefault(value));
            return Assert.Single(DdlCompiler.Render(builder.Nodes, PostgresProvider.Instance));
        }

        async Task<string> Sqlite(object value)
        {
            var node = (AlterColumn)new MigrationBuilder(SqliteProvider.Instance)
                .AlterColumn("t", "c", c => c.SetDefault(value)).Nodes.Single();
            var catalog = new RoutedCatalog(_ => null);
            catalog.Route = text => text.Contains("table_xinfo", StringComparison.Ordinal)
                ? Doubles.FakeDatabase.Rows(new[]
                {
                    new (string, object?)[]
                    {
                        ("cid", 0L), ("name", "id"), ("type", "integer"), ("notnull", 1L), ("dflt_value", null),
                        ("pk", 1L), ("hidden", 0L),
                    },
                    new (string, object?)[]
                    {
                        ("cid", 1L), ("name", "c"), ("type", "real"), ("notnull", 0L), ("dflt_value", null),
                        ("pk", 0L), ("hidden", 0L),
                    },
                })
                : text.Contains("sqlite_schema", StringComparison.Ordinal)
                    ? Doubles.FakeDatabase.Rows(new[]
                    {
                        new (string, object?)[]
                        {
                            ("type", "table"), ("name", "t"), ("tbl_name", "t"),
                            ("sql", "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" real)"),
                        },
                    })
                    : null;
            await using var connection = catalog.Connection();
            await using var unit = await SqliteProvider.Instance.Planner
                .BeginUnitAsync(connection, [node], CancellationToken.None);
            var planned = await unit.PlanAsync(node, new RoutedCatalog.Transaction(connection), CancellationToken.None);
            return planned.First().Text;
        }

        Assert.EndsWith("SET DEFAULT 12.34", Pg(12.34m), StringComparison.Ordinal);
        Assert.EndsWith("SET DEFAULT 1.5", Pg(1.5), StringComparison.Ordinal);
        Assert.Contains("\"c\" real DEFAULT '12.34'", await Sqlite(12.34m), StringComparison.Ordinal);
        Assert.Contains("\"c\" real DEFAULT 1.5", await Sqlite(1.5), StringComparison.Ordinal);
        foreach (var bad in new object[] { double.NaN, double.PositiveInfinity, float.NegativeInfinity })
            Assert.ThrowsAny<ArgumentException>(
                () => new MigrationBuilder(PostgresProvider.Instance).AlterColumn("t", "c", c => c.SetDefault(bad)));
    }

    // The non-goal of ORML-399 (openQuestions Q2): only the default of an AlterColumn is held to the rule. A BareLit
    // as the default of a hand-built ColumnDef is still written as it stands; changing that is a decision of its own.
    [Fact(DisplayName = "a BareLit default of a hand-built ColumnDef (CreateTable, AddColumn) is still written as it "
        + "stands, whatever its text (the non-goal of ORML-399)")]
    public void Column_definition_defaults_are_not_held_to_the_rule()
    {
        var column = new ColumnDef("c", new TypeRef(ColumnType.Double), true, false, new BareLit("NaN"));
        var create = new CreateTable("t", [column]);
        var add = new AddColumn("t", column);

        foreach (var provider in Providers)
        {
            DdlCompiler.Validate(create, provider);
            DdlCompiler.Validate(add, provider);
        }

        Assert.Contains("DEFAULT NaN", Assert.Single(DdlCompiler.Render([create], PostgresProvider.Instance)),
            StringComparison.Ordinal);
        Assert.Contains("DEFAULT NaN", Assert.Single(DdlCompiler.Render([add], PostgresProvider.Instance)),
            StringComparison.Ordinal);
    }

    // The build sets InvariantGlobalization, so the culture of the process never differs in CI; a consumer process in a
    // comma-decimal locale would, so the test makes one and holds the rule to the invariant culture.
    [Fact(DisplayName = "the rule does not depend on the culture of the thread: 1.5 passes and 1,5 is refused under a "
        + "comma-decimal culture")]
    public void The_rule_is_culture_invariant()
    {
        var comma = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        comma.NumberFormat.NumberDecimalSeparator = ",";
        comma.NumberFormat.NumberGroupSeparator = ".";
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = comma;

            Assert.Equal("9,50", 9.50m.ToString(CultureInfo.CurrentCulture));
            foreach (var provider in Providers)
            {
                DdlCompiler.Validate(Node("1.5"), provider);
                DdlCompiler.Validate(Node("-2.5E+3"), provider);
                Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(Node("1,5"), provider));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    // Every string of up to five characters over an alphabet that holds each class the grammar tells apart: digits,
    // the signs, the point, both exponent letters, white space, a line feed, a NUL, a letter, and a non-ASCII digit
    // (13^0..13^5).
    [Fact(DisplayName = "every string of up to five characters over the tell-apart alphabet is accepted exactly "
        + "when the independent reference accepts it")]
    public void Enumeration_equals_the_reference()
    {
        char[] alphabet = ['0', '1', '9', '+', '-', '.', 'e', 'E', ' ', '\n', '\0', 'x', '\u0663'];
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

        // The count of the reference itself (402234 strings in all), so a loop that stops looking is seen.
        Assert.Equal(3033, accepted);
        Assert.Equal(399201, refused);
    }

    // The public surface agrees with the reference for every string of up to three characters (one provider).
    [Fact(DisplayName = "validation refuses exactly what the reference refuses, for every string of up to three "
        + "characters")]
    public void Validation_equals_the_reference()
    {
        char[] alphabet = ['0', '1', '+', '-', '.', 'e', ' ', '\0', 'x', '\u0663'];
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
