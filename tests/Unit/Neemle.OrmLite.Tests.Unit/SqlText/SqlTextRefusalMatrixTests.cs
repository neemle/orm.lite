using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sql;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.SqlText;

// ORML-375 AC5 (section 0.17): the conformance matrix of the refusal of a NUL or an unpaired surrogate in a name, a
// string literal or a Like / ILike escape character. It is a HAND-WRITTEN table: the routes, the members, the
// parameter name each one reports and the index of each place are typed here; nothing is read from the writer or the
// serializers by reflection, and the routes are not enumerated from the code they check. A new call site of
// SqlWriter.Ident / Str (git grep '\.Ident(\|\.Str(\|Quoted(' src) needs a row.
// Referenced, not copied: SqlWriterTextRefusalTests (the writer itself, the message wording),
// SqlWriterLiteralValueNotEchoedTests, InvalidSqlTextCharacterTests (the 12 members through a context, at index 1:
// node form and StatementCompiler.Compile) and SqlTextIndexInCallerTextTests (the index with a backslash before
// the defect). This class adds what those do not reach: a defect at the first and the last place, the boundary halves
// U+DBFF and U+DFFF, the Fragment route, a hand-driven serializer, the DDL route, the PostgreSQL literal sites, and
// the well-formed controls with their exact text.
public sealed class SqlTextRefusalMatrixTests
{
    // Half of a surrogate pair at both ends of both ranges, and NUL.
    private static readonly int[] Units = [0, 0xD800, 0xDBFF, 0xDC00, 0xDFFF];

    private static readonly string[] Places = ["alone", "start", "middle", "last"];

    // The text and the index of the defect in it, typed by hand: "head" is four units long.
    private static (string Text, int Index) Place(int unit, string place) => place switch
    {
        "alone" => (((char)unit).ToString(), 0),
        "start" => ((char)unit + "tail", 0),
        "middle" => ("head" + (char)unit + "tail", 4),
        _ => ("head" + (char)unit, 4),
    };

    private static ISqlProvider Provider(string name) =>
        name == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    private static readonly string[] Providers = ["postgres", "sqlite"];

    // Every node below writes its text through the writer: a literal through Str, a name through Ident.
    private static readonly Dictionary<string, (Func<string, Node> Build, string Parameter)> Fragments = new()
    {
        ["StringLit"] = (t => new StringLit(t), "value"),
        ["TableRef"] = (t => new TableRef(t), "identifier"),
        ["ColumnRef"] = (t => new ColumnRef(t), "identifier"),
        ["JsonKeyText"] = (t => new JsonKeyText(new ColumnRef("doc"), new StringLit(t)), "value"),
    };

    // A cell is a unit, a place and an index, so xunit never has to serialize a lone surrogate.
    private static TheoryData<string, string, int, string> Cells(IEnumerable<string> routes)
    {
        var data = new TheoryData<string, string, int, string>();
        foreach (var route in routes)
            foreach (var provider in Providers)
                foreach (var unit in Units)
                    foreach (var place in Places)
                        data.Add(route, provider, unit, place);
        return data;
    }

    public static TheoryData<string, string, int, string> FragmentCells() => Cells(Fragments.Keys);

    [Theory(DisplayName = "R3 the Fragment route refuses a defect at every place with the parameter and the index")]
    [MemberData(nameof(FragmentCells))]
    public void The_fragment_route_refuses(string route, string provider, int unit, string place)
    {
        var (text, index) = Place(unit, place);
        var (build, parameter) = Fragments[route];

        var error = Assert.Throws<ArgumentException>(
            () => Provider(provider).CreateSerializer().Fragment(build(text)));

        Assert.Equal(parameter, error.ParamName);
        Assert.Contains($"U+{unit:X4} at index {index}", error.Message, StringComparison.Ordinal);
        if (parameter == "value") Assert.DoesNotContain("head", error.Message, StringComparison.Ordinal);
    }

    // A high half is paired only by a LOW half that follows it: a high half after a high half is not a pair, so the
    // first one is the lone half (QA mutant: any surrogate taken as the second half of a pair).
    private static readonly Dictionary<string, string> HighFirst = new()
    {
        ["high high"] = "\uD800\uD800",
        ["high high low"] = "\uD800\uD800\uDC00",
    };

    public static TheoryData<string, string, string> HighFirstCells()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var route in new[] { "StringLit", "TableRef" })
            foreach (var provider in Providers)
                foreach (var text in HighFirst.Keys)
                    data.Add(route, provider, text);
        return data;
    }

    [Theory(DisplayName = "R3 a high half before a high half is a lone half at index 0, in a literal and in a name")]
    [MemberData(nameof(HighFirstCells))]
    public void A_high_half_before_a_high_half_is_refused(string route, string provider, string which)
    {
        var (build, parameter) = Fragments[route];

        var error = Assert.Throws<ArgumentException>(
            () => Provider(provider).CreateSerializer().Fragment(build(HighFirst[which])));

        Assert.Equal(parameter, error.ParamName);
        Assert.Contains("U+D800", error.Message, StringComparison.Ordinal);
        Assert.Contains("index 0", error.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, string, int> EscapeCells()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var route in new[] { "Like", "ILike" })
            foreach (var provider in Providers)
                foreach (var unit in Units)
                    data.Add(route, provider, unit);
        return data;
    }

    [Theory(DisplayName = "R3 a Like / ILike escape character that is NUL or half a pair is refused, never written")]
    [MemberData(nameof(EscapeCells))]
    public void The_escape_character_is_refused(string route, string provider, int unit)
    {
        var escape = (char)unit;
        Node node = route == "Like"
            ? new Like(new StringLit("a"), new StringLit("b"), escape)
            : new ILike(new StringLit("a"), new StringLit("b"), escape);

        var error = Assert.Throws<ArgumentException>(() => Provider(provider).CreateSerializer().Fragment(node));

        Assert.Equal("value", error.ParamName);
        Assert.Contains($"U+{unit:X4} at index 0", error.Message, StringComparison.Ordinal);
    }

    // R4: the twelve members of the held class, built by hand here, written by a serializer driven directly (no
    // context, no StatementCompiler, no NameRules of the compile path). The parameter each member reports is typed.
    private static readonly Dictionary<string, (Func<string, Node> Build, string Parameter)> Members = new()
    {
        ["Aliased.Alias"] = (t => new Select([new Aliased(new IntLit(1), t)]), "identifier"),
        ["ColumnRef.Column"] = (t => new Select([new ColumnRef(t)], new TableRef("t")), "identifier"),
        ["CommonTable.Table"] = (t => new Select([new IntLit(1)],
            With: new With([new CommonTable(t, new Select([new IntLit(1)]))])), "identifier"),
        ["DeleteData.Column"] = (t => new DeleteData("t", t, [new IntLit(1)]), "identifier"),
        ["DeleteData.Table"] = (t => new DeleteData(t, "id", [new IntLit(1)]), "identifier"),
        ["InsertData.Table"] = (t => new InsertData(t, [new ColumnRef("id")], [new DataRow([new IntLit(1)])]),
            "identifier"),
        ["OrderTerm.Collation"] = (t => new Select([new ColumnRef("id")], new TableRef("t"),
            OrderBy: new OrderBy([new OrderTerm(new ColumnRef("id"), false, Collation: t)])), "identifier"),
        ["Star.Qualifier"] = (t => new Select([new Star(t)], new TableRef("t")), "identifier"),
        ["StringLit.Value"] = (t => new Select([new StringLit(t)]), "value"),
        ["TableRef.Table"] = (t => new Select([new IntLit(1)], new TableRef(t)), "identifier"),
    };

    public static TheoryData<string, string, int, string> MemberCells() => Cells(Members.Keys);

    [Theory(DisplayName = "R4 a hand-driven serializer refuses a defect in each member at every place")]
    [MemberData(nameof(MemberCells))]
    public void A_hand_driven_serializer_refuses(string member, string provider, int unit, string place)
    {
        var (text, index) = Place(unit, place);
        var (build, parameter) = Members[member];

        var error = Assert.Throws<ArgumentException>(
            () => Provider(provider).CreateSerializer().Serialize(build(text)));

        Assert.Equal(parameter, error.ParamName);
        Assert.Contains($"U+{unit:X4} at index {index}", error.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, string, int> EscapeMemberCells()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var member in new[] { "Like.Escape", "ILike.Escape" })
            foreach (var provider in Providers)
                foreach (var unit in Units)
                    data.Add(member, provider, unit);
        return data;
    }

    [Theory(DisplayName = "R4 a hand-driven serializer refuses a defective escape character of a whole Select")]
    [MemberData(nameof(EscapeMemberCells))]
    public void A_hand_driven_serializer_refuses_an_escape(string member, string provider, int unit)
    {
        var escape = (char)unit;
        Node test = member == "Like.Escape"
            ? new Like(new StringLit("a"), new StringLit("a"), escape)
            : new ILike(new StringLit("a"), new StringLit("a"), escape);

        var error = Assert.Throws<ArgumentException>(
            () => Provider(provider).CreateSerializer().Serialize(new Select([test])));

        Assert.Equal("value", error.ParamName);
        Assert.Contains($"U+{unit:X4} at index 0", error.Message, StringComparison.Ordinal);
    }

    // R5: the typed DDL route, Validate and Compile, a name and a default literal. This route keeps its own wording
    // (docs/migrations.md: it names the node and the kind), so only the exception type is asserted, and that no
    // statement is produced.
    private static readonly Dictionary<string, Func<string, Node>> Ddl = new()
    {
        ["CreateTable.Table"] = t => new CreateTable(t, [new ColumnDef("a", new TypeRef(ColumnType.Int32))]),
        ["ColumnDef.Column"] = t => new CreateTable("t", [new ColumnDef(t, new TypeRef(ColumnType.Int32))]),
        ["ColumnDef.Default"] = t => new CreateTable("t",
            [new ColumnDef("a", new TypeRef(ColumnType.Text), true, false, new StringLit(t))]),
        ["DropTable.Table"] = t => new DropTable(t),
        ["RenameTable.From"] = t => new RenameTable(t, "u"),
        ["RenameTable.To"] = t => new RenameTable("t", t),
    };

    public static TheoryData<string, string, int, string> DdlCells()
    {
        var data = new TheoryData<string, string, int, string>();
        foreach (var route in Ddl.Keys)
            foreach (var provider in Providers)
                foreach (var unit in Units)
                    foreach (var place in new[] { "alone", "middle" })
                        data.Add(route, provider, unit, place);
        return data;
    }

    [Theory(DisplayName = "R5 DdlCompiler.Validate and Compile refuse a defective name or default literal")]
    [MemberData(nameof(DdlCells))]
    public void The_ddl_route_refuses(string route, string provider, int unit, string place)
    {
        var (text, _) = Place(unit, place);
        var node = Ddl[route](text);

        Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(node, Provider(provider)));
        Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(node, Provider(provider)));
    }

    // R6: the literal sites that are not a StringLit node: the PostgreSQL text literal (the routine of every nested
    // statement, the EXECUTE text and a name used as a value), and the entity and table of a trash branch.
    public static TheoryData<int, string> LiteralCells()
    {
        var data = new TheoryData<int, string>();
        foreach (var unit in Units)
            foreach (var place in Places)
                data.Add(unit, place);
        return data;
    }

    [Theory(DisplayName = "R6 PostgresSerializer.TextLiteral refuses a defect with and without a backslash before it")]
    [MemberData(nameof(LiteralCells))]
    public void The_postgres_text_literal_refuses(int unit, string place)
    {
        var (text, index) = Place(unit, place);

        var plain = Assert.Throws<ArgumentException>(() => PostgresSerializer.TextLiteral(text));
        Assert.Equal("value", plain.ParamName);
        Assert.Contains($"U+{unit:X4} at index {index}", plain.Message, StringComparison.Ordinal);

        var escaped = Assert.Throws<ArgumentException>(() => PostgresSerializer.TextLiteral("\\" + text));
        Assert.Equal("value", escaped.ParamName);
        Assert.Contains($"U+{unit:X4} at index {index + 1}", escaped.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "R6 the entity and the table of a trash branch are literals, refused on both providers")]
    [MemberData(nameof(LiteralCells))]
    public void A_trash_branch_literal_is_refused(int unit, string place)
    {
        var (text, index) = Place(unit, place);
        foreach (var provider in Providers)
        {
            var branch = new SoftTrashBranch(text, "t", "id", null, "deleted_at", null, new Where([new IntLit(1)]));
            var entity = Assert.Throws<ArgumentException>(
                () => Provider(provider).CreateSerializer().Fragment(branch));
            Assert.Equal("value", entity.ParamName);
            Assert.Contains($"U+{unit:X4} at index {index}", entity.Message, StringComparison.Ordinal);

            var other = new SoftTrashBranch("e", text, "id", null, "deleted_at", null, new Where([new IntLit(1)]));
            var table = Assert.Throws<ArgumentException>(
                () => Provider(provider).CreateSerializer().Fragment(other));
            Assert.Equal("value", table.ParamName);
        }
    }

    // Bound parameter values are not statement text: a NUL travels as a parameter, and the statement compiles.
    [Theory(DisplayName = "NOT refused: a bound parameter value holding NUL or half a pair compiles as a parameter")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_bound_value_is_not_statement_text(string provider)
    {
        var select = new Select([new Param(1, "x\0y\uD800", "p")]);

        var statement = StatementCompiler.Compile(select, Provider(provider), StatementKind.Read);

        Assert.DoesNotContain('\0', statement.Text);
        Assert.DoesNotContain('\uD800', statement.Text);
    }

    // The controls: well-formed text is written as before, the exact text typed by hand.
    [Theory(DisplayName = "controls: well-formed text is written unchanged on both providers (a StringLit)")]
    [InlineData("postgres", "plain", "'plain'")]
    [InlineData("sqlite", "plain", "'plain'")]
    [InlineData("postgres", "it's", "'it''s'")]
    [InlineData("sqlite", "it's", "'it''s'")]
    [InlineData("postgres", "select", "'select'")]
    [InlineData("sqlite", "select", "'select'")]
    [InlineData("postgres", "Ünï côdé", "'Ünï côdé'")]
    [InlineData("sqlite", "Ünï côdé", "'Ünï côdé'")]
    [InlineData("postgres", "a😀b", "'a😀b'")]
    [InlineData("sqlite", "a😀b", "'a😀b'")]
    [InlineData("postgres", "😀", "'😀'")]
    [InlineData("sqlite", "😀", "'😀'")]
    [InlineData("postgres", "", "''")]
    [InlineData("sqlite", "", "''")]
    [InlineData("postgres", "a\\b", "E'a\\\\b'")]
    [InlineData("sqlite", "a\\b", "'a\\b'")]
    [InlineData("postgres", "a\\'b", "E'a\\\\''b'")]
    [InlineData("sqlite", "a\\'b", "'a\\''b'")]
    public void A_well_formed_literal_is_written_unchanged(string provider, string text, string expected) =>
        Assert.Equal(expected, Provider(provider).CreateSerializer().Fragment(new StringLit(text)));

    [Theory(DisplayName = "controls: a well-formed name is quoted with the quote doubled, a whole pair kept")]
    [InlineData("plain", "\"plain\"")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    [InlineData("select", "\"select\"")]
    [InlineData("a\\b", "\"a\\b\"")]
    [InlineData("t😀", "\"t😀\"")]
    [InlineData("😀", "\"😀\"")]
    [InlineData("", "\"\"")]
    public void A_well_formed_name_is_quoted(string name, string expected)
    {
        foreach (var provider in Providers)
            Assert.Equal(expected, Provider(provider).CreateSerializer().Fragment(new TableRef(name)));
    }

    // A Like escape is one char: a quote, a backslash, a wildcard and a non-ASCII character are the controls (a char
    // holds no whole pair, so that control lives on the literal and the name above).
    [Theory(DisplayName = "controls: a well-formed Like / ILike escape character is written as a literal")]
    [InlineData('\'', "''''", "''''")]
    [InlineData('!', "'!'", "'!'")]
    [InlineData('%', "'%'", "'%'")]
    [InlineData('_', "'_'", "'_'")]
    [InlineData('\\', "E'\\\\'", "'\\'")]
    [InlineData('é', "'é'", "'é'")]
    public void A_well_formed_escape_is_written(char escape, string postgres, string sqlite)
    {
        Node like = new Like(new StringLit("a"), new StringLit("b"), escape);
        Node ilike = new ILike(new StringLit("a"), new StringLit("b"), escape);
        var onPostgres = PostgresProvider.Instance.CreateSerializer();

        Assert.EndsWith("ESCAPE " + postgres, onPostgres.Fragment(like), StringComparison.Ordinal);
        Assert.EndsWith("ESCAPE " + postgres, PostgresProvider.Instance.CreateSerializer().Fragment(ilike),
            StringComparison.Ordinal);
        Assert.EndsWith("ESCAPE " + sqlite, SqliteProvider.Instance.CreateSerializer().Fragment(like),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "controls: a whole surrogate pair is a valid DDL name and a valid default literal")]
    public void A_whole_pair_passes_the_ddl_route()
    {
        foreach (var provider in Providers)
        {
            DdlCompiler.Validate(new CreateTable("t😀", [new ColumnDef("a😀", new TypeRef(ColumnType.Int32))]),
                Provider(provider));
            DdlCompiler.Validate(new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Text), true, false,
                new StringLit("x😀y"))]), Provider(provider));
        }
    }
}
