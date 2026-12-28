using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.IdentifierNames;

public sealed class PostgresWriterLimitTests
{
    private static readonly string Kept = new('n', 63);

    private static readonly string Long = new('n', 64);

    private static readonly NodeList None = NodeList.Empty;

    private static readonly Dictionary<string, Func<string, Node>> Positions = new()
    {
        ["quoted table"] = n => new DropTable(n),
        ["bare table"] = n => new TableRef(n, Bare: true),
        ["table alias"] = n => new TableRef("t", n),
        ["bare column"] = n => new ColumnRef(n, Bare: true),
        ["alias reference"] = n => new AliasRef(n),
        ["star qualifier"] = n => new Star(n),
        ["relation"] = n => new PgRelation(n),
        ["relation alias"] = n => new PgRelation("t", n),
        ["called function"] = n => new PgCall(n, None),
        ["trigger"] = n => new PgCreateTrigger(n, "INSERT", "t", false, "f", None),
        ["trigger function"] = n => new PgCreateTrigger("g", "INSERT", "t", false, n, None),
        ["plain index"] = n => new PgPlainIndex(n, "t", None),
        ["plain index table"] = n => new PgPlainIndex("i", n, None),
        ["comment subject"] = n => new PgComment("INDEX", new PgName(n), null, new NullLit()),
        ["inside a block"] = n => new PgBlock("b", None, NodeList.Of([new DropTable(n)])),
        ["inside an execute"] = n => new PgExecuteStatement(new DropTable(n)),
        ["bare inside an execute inside a block"] = n =>
            new PgBlock("b", None, NodeList.Of([new PgExecuteStatement(new PgCall(n, None))])),
    };

    public static TheoryData<string> Labels => [.. Positions.Keys];

    private static SerializedStatement Serialize(Node node) => new PostgresSerializer().Serialize(node);

    [Theory(DisplayName = "the PostgreSQL serializer on its own refuses a 64-byte name and writes a 63-byte one")]
    [MemberData(nameof(Labels))]
    public void A_name_position_is_held(string label)
    {
        var build = Positions[label];

        var refusal = Assert.Throws<IdentifierTooLongException>(() => Serialize(build(Long)));
        var text = Serialize(build(Kept)).Text;

        Assert.Equal(("postgres", "identifier", Long, 64, 63),
            (refusal.Provider, refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
        Assert.Contains(Kept, text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the writer counts bytes: 22 three-byte characters are refused and 21 are written")]
    [InlineData(false)]
    [InlineData(true)]
    public void The_writer_counts_bytes(bool bare)
    {
        Node Node(int count) => new TableRef(new string('€', count), Bare: bare);

        var refusal = Assert.Throws<IdentifierTooLongException>(() => Serialize(Node(22)));

        Assert.Equal(66, refusal.Bytes);
        Assert.Contains(new string('€', 21), Serialize(Node(21)).Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "each dot-separated part of a bare name is held on its own")]
    public void A_dotted_bare_name_is_held_part_by_part()
    {
        var text = Serialize(new PgCall(Kept + "." + Kept, None)).Text;
        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => Serialize(new PgCall(Kept + "." + Long, None)));

        Assert.Contains(Kept + "." + Kept, text, StringComparison.Ordinal);
        Assert.Equal(Long, refusal.Name);
    }

    [Theory(DisplayName = "the text rule comes before the length rule in the writer")]
    [InlineData(false)]
    [InlineData(true)]
    public void The_text_rule_comes_first(bool bare)
    {
        var refusal = Assert.Throws<ArgumentException>(() => Serialize(new TableRef(Long + "\0", Bare: bare)));

        Assert.Equal("identifier", refusal.ParamName);
    }

    [Fact(DisplayName = "a sequence draw on its own holds the sequence name, the text rule first")]
    public void A_sequence_draw_is_held()
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(() => Serialize(new NextValue(Long, 1)));
        var defect = Assert.Throws<ArgumentException>(() => Serialize(new NextValue(Long + "\0", 1)));

        Assert.Equal(("sequence", Long), (refusal.Kind, refusal.Name));
        Assert.Equal("NextValue.sequence", defect.ParamName);
        Assert.Equal(Kept, Assert.Single(Serialize(new NextValue(Kept, 1)).Parameters).Value);
    }

    [Fact(DisplayName = "the statement text carriers are written whatever their length")]
    public void A_text_carrier_is_not_a_name()
    {
        var long80 = new string('n', 80);
        Node[] carriers =
        [
            new PgName(long80),
            new PgCast(new IntLit(1), long80),
            new PgDeclare(long80, long80),
            new PgQuery(NodeList.Of([new IntLit(1)]), new PgName("t"), Into: long80),
            new PgSetLocal(long80, new IntLit(1)),
            new PgBlock(long80, None, None),
            new PgDataLiteral(long80),
            new RawSql(null, long80),
            new BareLit(long80),
        ];

        foreach (var carrier in carriers)
            Assert.Contains(long80, Serialize(carrier).Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the writer limit is the limit and the id the PostgreSQL provider states")]
    public void The_writer_limit_is_the_providers()
    {
        var provider = PostgresProvider.Instance;

        Assert.Equal((provider.Id, provider.Capabilities.MaxIdentifierBytes!.Value),
            new PostgresSerializer().IdentifierLimit);
    }

    [Fact(DisplayName = "the SQLite serializer states no limit and writes a long name")]
    public void The_sqlite_serializer_holds_nothing()
    {
        var serializer = SqliteProvider.Instance.CreateSerializer();

        Assert.Contains(Long, serializer.Serialize(new DropTable(Long)).Text, StringComparison.Ordinal);
    }
}
