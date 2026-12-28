using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-399 (gap L-AD of the QA of PR 61): DeclaredIdentifiers holds the table an AddConstraint only looks up to the text
// rule, so a hand-built AddConstraint on a table with a NUL or a lone surrogate is refused by Validate as by Compile,
// by the member AddConstraint.table. This class pins that arm and nothing else: the arms of the other nodes are pinned
// by HandBuiltNameTextTests (as far as its cases go) and AlterColumnNameTextTests (AlterColumn). The mutant that
// removes this arm kept the whole suite green.
public sealed class AddConstraintNameTextTests
{
    private const string Member = "AddConstraint.table";

    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    private static readonly Dictionary<string, Func<TableConstraintDef>> Definitions = new()
    {
        ["unique"] = () => new UniqueDef("uq", [new ColumnRef("c")]),
        ["check"] = () => new CheckDef("ck", new BoolLit(true)),
    };

    // A lone surrogate does not survive an attribute argument (it reads back as U+FFFD) and xUnit drops it as theory
    // data too, so a row names the text and the test builds it.
    private static readonly Dictionary<string, string> Tables = new()
    {
        ["a NUL inside"] = "a\0b",
        ["a lone high surrogate"] = "a\uD800b",
        ["a lone low surrogate"] = "a\uDC00b",
        ["only a NUL"] = "\0",
    };

    public static TheoryData<string, string, bool> Refused
    {
        get
        {
            var data = new TheoryData<string, string, bool>();
            foreach (var kind in Definitions.Keys)
                foreach (var text in Tables.Keys)
                    foreach (var guarded in new[] { false, true })
                        data.Add(kind, text, guarded);
            return data;
        }
    }

    public static TheoryData<string> Kinds => [.. Definitions.Keys];

    private static AddConstraint Add(string kind, string table, bool guarded = false) =>
        new(table, Definitions[kind]()) { IfNotExists = guarded };

    [Theory(DisplayName = "Validate and Compile refuse an AddConstraint on a table with a NUL or lone surrogate "
        + "by AddConstraint.table")]
    [MemberData(nameof(Refused))]
    public void A_defective_table_is_refused_by_validate_and_compile(string kind, string text, bool guarded)
    {
        var node = Add(kind, Tables[text], guarded);

        foreach (var provider in Providers)
        {
            var validate = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(node, provider));
            var compile = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(node, provider));

            Assert.Equal(Member, validate.ParamName);
            Assert.Equal(Member, compile.ParamName);
            Assert.DoesNotContain('\0', validate.Message);
        }
    }

    [Fact(DisplayName = "MigrationBuilder.Add does not check an AddConstraint; "
        + "Render refuses its table by the same member")]
    public void Add_defers_the_refusal_to_render()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance).Add(Add("unique", "a\0b"));

        var refusal = Assert.ThrowsAny<ArgumentException>(() => builder.Render(PostgresProvider.Instance));

        Assert.Equal(Member, refusal.ParamName);
    }

    [Theory(DisplayName = "an AddConstraint on a well-formed table (quotes, a surrogate pair, 63 bytes) "
        + "passes Validate")]
    [MemberData(nameof(Kinds))]
    public void A_well_formed_table_passes(string kind)
    {
        foreach (var table in new[] { "a\"b", "a😀b", new string('n', 63) })
            foreach (var provider in Providers)
                DdlCompiler.Validate(Add(kind, table), provider);
    }

    [Fact(DisplayName = "an AddConstraint on a table over 63 bytes is refused on PostgreSQL, and SQLite states no limit")]
    public void A_long_table_is_refused_where_a_limit_is_stated()
    {
        var node = Add("unique", new string('n', 64));

        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => DdlCompiler.Validate(node, PostgresProvider.Instance));

        Assert.Equal("table", refusal.Kind);
        DdlCompiler.Validate(Add("unique", new string('n', 63)), PostgresProvider.Instance);
        DdlCompiler.Validate(node, SqliteProvider.Instance);
    }
}
