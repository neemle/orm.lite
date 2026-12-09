using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.InsertFromSelect;

// ORML-285 U1 and U2 on the Unit tier: what MigrationBuilder.InsertSelect and SelectSource record, and every refusal at the
// call (by argument name, before any node is recorded). The Unit tier states each refusal once; the Integration tier shows
// the same calls refused live.
public sealed class InsertSelectBuilderTests
{
    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    private static SelectSource Source() => SelectSource.From("src", "s").Select(ColumnValue.Column("s", "id"));

    private static readonly ColumnPredicate On = ColumnPredicate.Equal(ColumnValue.Column("o", "a_id"), ColumnValue.Column("s", "id"));

    // A name that is named, not passed: a lone surrogate does not survive the serialization of test data.
    private static string Bad(string kind) => kind switch
    {
        "empty" => "",
        "space" => " ",
        "nul inside" => "a\0b",
        "high inside" => "a\uD83Db",
        "low" => "\uDE00",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static TheoryData<string> BadNames() => ["empty", "space", "nul inside", "high inside", "low"];

    private static T Refused<T>(MigrationBuilder builder, Action call, string parameter) where T : ArgumentException
    {
        var refusal = Assert.Throws<T>(call);
        Assert.Equal(parameter, refusal.ParamName);
        Assert.Empty(builder.Nodes);
        return refusal;
    }

    [Fact(DisplayName = "ORML-285 AC1 InsertSelect records one InsertSelect node: the quoted target columns in order, the source as a Select, and no conflict")]
    public void Records_one_node()
    {
        var builder = Builder().InsertSelect("t", ["a", "b"], SelectSource.From("src", "s").Select(ColumnValue.Column("s", "x"), ColumnValue.Text("k")));

        var node = Assert.IsType<InsertSelect>(Assert.Single(builder.Nodes));
        Assert.Equal("t", node.Table);
        Assert.Equal<Node>([new ColumnRef("a"), new ColumnRef("b")], node.Columns.ToList());
        Assert.Equal(
            new Select([new ColumnRef("x", new AliasRef("s")), new StringLit("k")], new TableRef("src", "s")),
            node.Source);
        Assert.Null(node.Conflict);
        Assert.Equal(["INSERT INTO \"t\" (\"a\", \"b\") SELECT s.\"x\", 'k' FROM \"src\" s"], builder.Render(PostgresProvider.Instance));
        Assert.Equal(["INSERT INTO \"t\" (\"a\", \"b\") SELECT s.\"x\", 'k' FROM \"src\" s"], builder.Render(SqliteProvider.Instance));
    }

    [Fact(DisplayName = "ORML-285 AC1 the source records each join in order with its alias and condition, the where as one Where of its predicate, and Distinct")]
    public void Records_the_whole_source()
    {
        var source = SelectSource.From("src", "s")
            .InnerJoin("o", "o", On)
            .LeftJoin("p", "p", ColumnPredicate.Equal(ColumnValue.Column("p", "a_id"), ColumnValue.Column("s", "id")))
            .Select(ColumnValue.Column("s", "id"), ColumnValue.Lower(ColumnValue.Column("o", "name")))
            .Where(ColumnPredicate.Greater(ColumnValue.Column("s", "id"), ColumnValue.Integer(3)))
            .Distinct();

        var node = Assert.IsType<InsertSelect>(Assert.Single(Builder().InsertSelect("t", ["a", "b"], source, ["a"]).Nodes));

        Assert.Equal(
            new Select(
                [new ColumnRef("id", new AliasRef("s")), ColumnValue.Lower(ColumnValue.Column("o", "name")).ToNode()],
                new TableRef("src", "s"),
                new Where([new Compare(CompareOp.Greater, new ColumnRef("id", new AliasRef("s")), new IntLit(3))]),
                Joins: [new InnerJoin(new TableRef("o", "o"), On.ToNode()), new LeftJoin(new TableRef("p", "p"), new Compare(CompareOp.Equal, new ColumnRef("a_id", new AliasRef("p")), new ColumnRef("id", new AliasRef("s"))))])
            { Distinct = true },
            node.Source);
        Assert.Equal(new Conflict([new ColumnRef("a")]), node.Conflict);
    }

    [Fact(DisplayName = "ORML-285 AC10 a conflict key records the do-nothing Conflict over the quoted key columns in order")]
    public void Records_the_conflict()
    {
        var source = SelectSource.From("src", "s").Select(ColumnValue.Column("s", "a"), ColumnValue.Column("s", "b"));

        var node = Assert.IsType<InsertSelect>(Assert.Single(Builder().InsertSelect("t", ["a", "b"], source, ["b", "a"]).Nodes));

        Assert.Equal(new Conflict([new ColumnRef("b"), new ColumnRef("a")]), node.Conflict);
    }

    [Fact(DisplayName = "ORML-285 AC5 an InsertSelect is recorded in declared order beside the other operations")]
    public void Order_is_kept()
    {
        var builder = Builder().DeleteDataWhere("t", ColumnPredicate.Always()).InsertSelect("t", ["a"], Source()).DeleteData("t", "a", 1);

        Assert.Equal(["DeleteDataWhere", "InsertSelect", "DeleteData"], builder.Nodes.Select(n => n.GetType().Name));
    }

    [Fact(DisplayName = "ORML-285 AC5 a null table is refused as a null argument naming table, and the message names the member")]
    public void A_null_table()
    {
        var builder = Builder();

        Assert.Contains("InsertSelect", Refused<ArgumentNullException>(builder, () => builder.InsertSelect(null!, ["a"], Source()), "table").Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-285 AC5 a table that is blank, or holds a NUL character or half of a surrogate pair, is refused by name before any node is recorded")]
    [MemberData(nameof(BadNames))]
    public void A_bad_table(string kind)
    {
        var builder = Builder();

        Assert.Contains("InsertSelect", Refused<ArgumentException>(builder, () => builder.InsertSelect(Bad(kind), ["a"], Source()), "table").Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 AC5 a null or empty column list, a null element and a column that is not a name are refused by name and position")]
    public void A_bad_column_list()
    {
        var builder = Builder();

        Refused<ArgumentNullException>(builder, () => builder.InsertSelect("t", null!, Source()), "columns");
        Assert.Equal(typeof(ArgumentException), Refused<ArgumentException>(builder, () => builder.InsertSelect("t", [], Source()), "columns").GetType());
        Refused<ArgumentNullException>(builder, () => builder.InsertSelect("t", ["a", null!], SelectSource.From("src", "s").Select(ColumnValue.Integer(1), ColumnValue.Integer(2))), "columns[1]");
        foreach (var kind in new[] { "empty", "space", "nul inside", "high inside", "low" })
            Refused<ArgumentException>(builder, () => builder.InsertSelect("t", ["a", Bad(kind)], SelectSource.From("src", "s").Select(ColumnValue.Integer(1), ColumnValue.Integer(2))), "columns[1]");
    }

    [Fact(DisplayName = "ORML-285 AC5 a repeated target column is refused naming the column, both positions and the member")]
    public void A_duplicate_column()
    {
        var builder = Builder();

        var duplicate = Refused<ArgumentException>(builder, () => builder.InsertSelect("t", ["a", "b", "a"], SelectSource.From("src", "s").Select(ColumnValue.Integer(1), ColumnValue.Integer(2), ColumnValue.Integer(3))), "columns");

        Assert.Contains("'a'", duplicate.Message, StringComparison.Ordinal);
        Assert.Contains("columns[0]", duplicate.Message, StringComparison.Ordinal);
        Assert.Contains("columns[2]", duplicate.Message, StringComparison.Ordinal);
        Assert.Contains("InsertSelect", duplicate.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 AC5 two target columns that differ only in case are two columns at the call: only SQLite reads them as one, and its planner refuses them")]
    public void The_call_compares_names_exactly()
    {
        var builder = Builder().InsertSelect("t", ["a", "A"], SelectSource.From("src", "s").Select(ColumnValue.Integer(1), ColumnValue.Integer(2)));

        Assert.Single(builder.Nodes);
        Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate(builder.Nodes));
        DdlCompiler.Validate(builder.Nodes[0], PostgresProvider.Instance);
    }

    [Fact(DisplayName = "ORML-285 AC5 a null source, and a source with no projection, are refused naming source")]
    public void A_bad_source()
    {
        var builder = Builder();

        Refused<ArgumentNullException>(builder, () => builder.InsertSelect("t", ["a"], null!), "source");
        var none = Refused<ArgumentException>(builder, () => builder.InsertSelect("t", ["a"], SelectSource.From("src", "s")), "source");

        Assert.Contains("Select", none.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 AC3 a count mismatch, either way, is refused naming source and both counts, before any node is recorded")]
    public void A_count_mismatch()
    {
        var builder = Builder();

        var few = Refused<ArgumentException>(builder, () => builder.InsertSelect("t", ["a", "b", "c"], SelectSource.From("src", "s").Select(ColumnValue.Integer(1), ColumnValue.Integer(2))), "source");
        var many = Refused<ArgumentException>(builder, () => builder.InsertSelect("t", ["a"], SelectSource.From("src", "s").Select(ColumnValue.Integer(1), ColumnValue.Integer(2))), "source");

        Assert.Contains("2 term(s)", few.Message, StringComparison.Ordinal);
        Assert.Contains("3 target column(s)", few.Message, StringComparison.Ordinal);
        Assert.Contains("1 target column(s)", many.Message, StringComparison.Ordinal);
        Assert.Contains("2 term(s)", many.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 AC10 a conflict key that is empty, holds a null, a bad name or a repeat is refused naming conflictKey and the position")]
    public void A_bad_conflict_key()
    {
        var builder = Builder();

        Assert.Equal(typeof(ArgumentException), Refused<ArgumentException>(builder, () => builder.InsertSelect("t", ["a"], Source(), []), "conflictKey").GetType());
        Refused<ArgumentNullException>(builder, () => builder.InsertSelect("t", ["a"], Source(), ["a", null!]), "conflictKey[1]");
        Refused<ArgumentException>(builder, () => builder.InsertSelect("t", ["a"], Source(), ["a", Bad("nul inside")]), "conflictKey[1]");
        var repeat = Refused<ArgumentException>(builder, () => builder.InsertSelect("t", ["a"], Source(), ["a", "a"]), "conflictKey");

        Assert.Contains("conflictKey[0]", repeat.Message, StringComparison.Ordinal);
        Assert.Contains("conflictKey[1]", repeat.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 AC5 the checks run in the order table, columns, source, count, conflict key, and a refusal leaves the builder as it was")]
    public void Order_of_checks_and_no_record()
    {
        var builder = Builder().DeleteDataWhere("t", ColumnPredicate.Always());

        Refused<ArgumentNullException>(Builder(), () => Builder().InsertSelect(null!, null!, null!), "table");
        Assert.Equal("columns", Assert.Throws<ArgumentNullException>(() => builder.InsertSelect("t", null!, null!)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => builder.InsertSelect("t", ["a"], null!)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentException>(() => builder.InsertSelect("t", ["a", "b"], Source(), [])).ParamName);
        Assert.Equal("conflictKey", Assert.Throws<ArgumentException>(() => builder.InsertSelect("t", ["a"], Source(), [])).ParamName);

        Assert.Single(builder.Nodes);
    }

    // ---- SelectSource

    // The select a source stands for, seen as the builder records it: a source holds no public member that shows it.
    private static Select Recorded(SelectSource source, int columns = 1) =>
        Assert.IsType<InsertSelect>(Assert.Single(Builder().InsertSelect("t", [.. Enumerable.Range(0, columns).Select(i => "c" + i)], source).Nodes)).Source;

    [Fact(DisplayName = "ORML-285 AC1 SelectSource is immutable: every method returns a new source and the one it was called on is unchanged")]
    public void The_source_is_immutable()
    {
        var start = SelectSource.From("src", "s");
        var joined = start.InnerJoin("o", "o", On);
        var projected = joined.Select(ColumnValue.Integer(1));
        var filtered = projected.Where(ColumnPredicate.Always());
        var distinct = filtered.Distinct();

        Assert.All(new[] { joined, projected, filtered, distinct }, s => Assert.NotSame(start, s));
        Assert.Throws<ArgumentException>(() => Recorded(start));
        Assert.Throws<ArgumentException>(() => Recorded(joined));
        Assert.Equal(new Select([new IntLit(1)], new TableRef("src", "s"), Joins: [new InnerJoin(new TableRef("o", "o"), On.ToNode())]), Recorded(projected));
        Assert.False(Recorded(projected).Distinct);
        Assert.Null(Recorded(projected).Where);
        Assert.True(Recorded(distinct).Distinct);
        Assert.NotNull(Recorded(distinct).Where);
        Assert.False(Recorded(filtered).Distinct);
    }

    [Fact(DisplayName = "ORML-285 AC1 a source built once can be used for two inserts and gives two equal trees")]
    public void A_source_is_reusable()
    {
        var source = Source();
        var builder = Builder().InsertSelect("t", ["a"], source).InsertSelect("u", ["a"], source);

        Assert.Equal(((InsertSelect)builder.Nodes[0]).Source, ((InsertSelect)builder.Nodes[1]).Source);
    }

    [Fact(DisplayName = "ORML-285 AC5 a second Select, Where or Distinct is an invalid operation naming the member, and a join after the projection is allowed")]
    public void A_second_call_is_refused()
    {
        var source = Source();

        Assert.Contains("Select", Assert.Throws<InvalidOperationException>(() => source.Select(ColumnValue.Integer(1))).Message, StringComparison.Ordinal);
        var filtered = source.Where(ColumnPredicate.Always());
        Assert.Contains("Where", Assert.Throws<InvalidOperationException>(() => filtered.Where(ColumnPredicate.Always())).Message, StringComparison.Ordinal);
        var distinct = source.Distinct();
        Assert.Contains("Distinct", Assert.Throws<InvalidOperationException>(() => distinct.Distinct()).Message, StringComparison.Ordinal);
        Assert.NotNull(source.InnerJoin("o", "o", On));
    }

    [Fact(DisplayName = "ORML-285 AC5 Select refuses a null array, no term and a null term naming terms and the position; the null literal is a legal term")]
    public void Bad_terms()
    {
        var start = SelectSource.From("src", "s");

        Assert.Equal("terms", Assert.Throws<ArgumentNullException>(() => start.Select(null!)).ParamName);
        Assert.Equal("terms", Assert.Throws<ArgumentException>(() => start.Select()).ParamName);
        Assert.Equal("terms[1]", Assert.Throws<ArgumentNullException>(() => start.Select(ColumnValue.Integer(1), null!)).ParamName);
        Assert.Equal(new NullLit(), Recorded(start.Select(ColumnValue.NullLiteral())).Columns.Single());
    }

    [Fact(DisplayName = "ORML-285 AC5 Where and the join condition refuse null naming where and on, and a null alias is a null argument naming alias")]
    public void Bad_filters_and_conditions()
    {
        var start = SelectSource.From("src", "s");

        Assert.Equal("where", Assert.Throws<ArgumentNullException>(() => start.Where(null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => start.InnerJoin("o", "o", null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => start.LeftJoin("o", "o", null!)).ParamName);
        Assert.Equal("alias", Assert.Throws<ArgumentNullException>(() => SelectSource.From("src", null!)).ParamName);
        Assert.Equal("alias", Assert.Throws<ArgumentNullException>(() => start.InnerJoin("o", null!, On)).ParamName);
        Assert.Equal("table", Assert.Throws<ArgumentNullException>(() => SelectSource.From(null!, "s")).ParamName);
        Assert.Equal("table", Assert.Throws<ArgumentNullException>(() => start.LeftJoin(null!, "o", On)).ParamName);
    }

    [Theory(DisplayName = "ORML-285 AC16 a table of a source that is blank, or holds a NUL character or half of a surrogate pair, is refused naming table")]
    [MemberData(nameof(BadNames))]
    public void A_bad_source_table(string kind)
    {
        Assert.Equal("table", Assert.Throws<ArgumentException>(() => SelectSource.From(Bad(kind), "s")).ParamName);
        Assert.Equal("table", Assert.Throws<ArgumentException>(() => SelectSource.From("src", "s").InnerJoin(Bad(kind), "o", On)).ParamName);
    }

    public static TheoryData<string> BadAliases() =>
        ["", " ", "1a", "a b", "a-b", "a\"b", "a;b", "a.b", "é", "a\0b", "select", "SELECT", "Join", "left", "true", "on", "where", "from"];

    [Theory(DisplayName = "ORML-285 AC16 an alias that is empty, not a plain name or a reserved word is refused naming alias, for the first table, a join and a qualified column")]
    [MemberData(nameof(BadAliases))]
    public void A_bad_alias(string alias)
    {
        Assert.Equal("alias", Assert.Throws<ArgumentException>(() => SelectSource.From("src", alias)).ParamName);
        Assert.Equal("alias", Assert.Throws<ArgumentException>(() => SelectSource.From("src", "s").InnerJoin("o", alias, On)).ParamName);
        Assert.Equal("alias", Assert.Throws<ArgumentException>(() => SelectSource.From("src", "s").LeftJoin("o", alias, On)).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentException>(() => ColumnValue.Column(alias, "id")).ParamName);
    }

    [Theory(DisplayName = "ORML-285 AC16 a plain alias that is not a reserved word is accepted, whatever its case or length")]
    [InlineData("s")]
    [InlineData("_s")]
    [InlineData("Src_1")]
    [InlineData("a1b2c3")]
    [InlineData("srcs")]
    public void A_plain_alias_passes(string alias) => Assert.NotNull(SelectSource.From("src", alias));

    [Fact(DisplayName = "ORML-285 AC8 two aliases of one source that are equal ignoring ASCII case are refused, a self-join uses two aliases, and the first alias counts too")]
    public void Aliases_are_distinct()
    {
        var start = SelectSource.From("src", "s");

        Assert.Equal("alias", Assert.Throws<ArgumentException>(() => start.InnerJoin("src", "S", On)).ParamName);
        Assert.Equal("alias", Assert.Throws<ArgumentException>(() => start.InnerJoin("src", "s", On)).ParamName);
        Assert.Equal("alias", Assert.Throws<ArgumentException>(() => start.InnerJoin("o", "o", On).LeftJoin("p", "O", On)).ParamName);
        Assert.NotNull(start.InnerJoin("src", "t", On).LeftJoin("src", "u", On));
    }

    [Fact(DisplayName = "ORML-285 AC8 ColumnValue.Column(source, name) is a column qualified by its alias; its refusals name source and name")]
    public void Qualified_column()
    {
        Assert.Equal(new ColumnRef("id", new AliasRef("s")), ColumnValue.Column("s", "id").ToNode());
        Assert.Equal(ColumnValue.Column("s", "id"), ColumnValue.Column("s", "id"));
        Assert.NotEqual(ColumnValue.Column("s", "id"), ColumnValue.Column("t", "id"));
        Assert.NotEqual(ColumnValue.Column("s", "id"), ColumnValue.Column("id"));
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => ColumnValue.Column(null!, "id")).ParamName);
        Assert.Equal("name", Assert.Throws<ArgumentNullException>(() => ColumnValue.Column("s", null!)).ParamName);
        foreach (var kind in new[] { "empty", "space", "nul inside", "high inside", "low" })
            Assert.Equal("name", Assert.Throws<ArgumentException>(() => ColumnValue.Column("s", Bad(kind))).ParamName);
        Assert.Equal(new ColumnRef("a\"b; DROP", new AliasRef("s")), ColumnValue.Column("s", "a\"b; DROP").ToNode());
    }

    [Fact(DisplayName = "ORML-285 AC13 ColumnValue.NewUuid is the generated uuid leaf, equal to another")]
    public void NewUuid_term()
    {
        Assert.Equal(new NewUuid(), ColumnValue.NewUuid().ToNode());
        Assert.Equal(ColumnValue.NewUuid(), ColumnValue.NewUuid());
    }
}
