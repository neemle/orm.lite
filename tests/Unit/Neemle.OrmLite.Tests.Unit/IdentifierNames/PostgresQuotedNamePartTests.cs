using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.IdentifierNames;

public sealed class PostgresQuotedNamePartTests
{
    private static readonly NodeList None = NodeList.Empty;

    private static readonly Dictionary<string, Func<string, Node>> Positions = new()
    {
        ["relation"] = n => new PgRelation(n),
        ["relation alias"] = n => new PgRelation("t", n),
        ["called function"] = n => new PgCall(n, None),
        ["trigger"] = n => new PgCreateTrigger(n, "INSERT", "t", false, "f", None),
        ["trigger function"] = n => new PgCreateTrigger("g", "INSERT", "t", false, n, None),
        ["plain index"] = n => new PgPlainIndex(n, "t", None),
        ["plain index table"] = n => new PgPlainIndex("i", n, None),
        ["comment subject"] = n => new PgComment("INDEX", new PgName(n), null, new NullLit()),
    };

    public static TheoryData<string> Labels => [.. Positions.Keys];

    private static string Quoted(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    [Theory(DisplayName = "a quoted name that holds a dot or a quote is held as one name, without its delimiters, "
        + "on Validate and on the serializer")]
    [MemberData(nameof(Labels))]
    public void A_quoted_name_is_one_name(string label)
    {
        var build = Positions[label];
        var dotted = new string('a', 31) + "." + new string('b', 31);
        var doubled = new string('a', 20) + "\"." + new string('b', 41);

        foreach (var kept in new[] { dotted, doubled })
        {
            var node = build(Quoted(kept));
            var longer = build(Quoted(kept + "z"));

            DdlCompiler.Validate(node, PostgresProvider.Instance);
            var text = new PostgresSerializer().Serialize(node).Text;
            var atNode = Assert.Throws<IdentifierTooLongException>(
                () => DdlCompiler.Validate(longer, PostgresProvider.Instance));
            var atWriter = Assert.Throws<IdentifierTooLongException>(() => new PostgresSerializer().Serialize(longer));

            Assert.Contains(Quoted(kept), text, StringComparison.Ordinal);
            Assert.Equal((kept + "z", 64), (atNode.Name, atNode.Bytes));
            Assert.Equal((kept + "z", 64), (atWriter.Name, atWriter.Bytes));
        }
    }

    [Theory(DisplayName = "a name is split at a dot outside double quotes only")]
    [InlineData("a", new[] { "a" })]
    [InlineData("a.b", new[] { "a", "b" })]
    [InlineData("s.\"n.m\"", new[] { "s", "n.m" })]
    [InlineData("\"a\".\"b\"", new[] { "a", "b" })]
    [InlineData("\"a\"\".b\"", new[] { "a\".b" })]
    [InlineData("\"a.b", new[] { "a.b" })]
    [InlineData("a.", new[] { "a", "" })]
    public void Parts_are_split_outside_quotes(string name, string[] parts) =>
        Assert.Equal(parts, SqlWriter.NameParts(name));

    [Fact(DisplayName = "the table of a hand-built trigger is written quoted as one name, so a dot does not split it")]
    public void A_trigger_table_is_one_name()
    {
        var table = new string('a', 32) + "." + new string('b', 31);
        var node = new PgCreateTrigger("g", "INSERT", table, false, "f", None);

        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => DdlCompiler.Validate(node, PostgresProvider.Instance));

        Assert.Equal(("table", table, 64), (refusal.Kind, refusal.Name, refusal.Bytes));
    }
}
