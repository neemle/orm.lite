using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-283: a node built by hand and added with MigrationBuilder.Add(Node) is held to the same rules as a builder call,
// on every provider and before the capability check; and the names a comment op addresses are checked for length.
public sealed class CommentNodeChecksTests
{
    public static TheoryData<string, SetComment, string> Bad => new()
    {
        { "empty table", new SetComment("", null, "x"), "Table" },
        { "empty table on a column op", new SetComment("", "c", "x"), "Table" },
        { "empty column", new SetComment("t", "", "x"), "Column" },
        { "empty text", new SetComment("t", null, ""), "Text" },
        { "empty text on a column op", new SetComment("t", "c", ""), "Text" },
        { "a NUL in the text", new SetComment("t", null, "a\0b"), "Text" },
        { "a NUL at the end of the text", new SetComment("t", "c", "ab\0"), "Text" },
        { "an empty prior text", new SetComment("t", null, "x") { Prior = new PriorComment("") }, "Prior" },
        { "a NUL in the prior text", new SetComment("t", "c", "x") { Prior = new PriorComment("a\0") }, "Prior" },
    };

    [Theory(DisplayName = "a hand-built bad node is refused by Validate and by Compile on PostgreSQL and on SQLite, by the field's name, before the capability check")]
    [MemberData(nameof(Bad))]
    public void A_bad_node_is_refused_everywhere(string why, SetComment node, string field)
    {
        foreach (ISqlProvider provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            var validate = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(node, provider));
            var compile = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(node, provider));

            Assert.Equal(field, validate.ParamName);
            Assert.Equal(field, compile.ParamName);
            Assert.Contains(field, validate.Message, StringComparison.Ordinal);
        }
        Assert.True(why.Length > 0);
    }

    [Fact(DisplayName = "a hand-built node with no table at all is refused as a null argument by the name Table")]
    public void A_null_table()
    {
        var refusal = Assert.Throws<ArgumentNullException>(() => DdlCompiler.Validate(new SetComment(null!, null, "x"), PostgresProvider.Instance));

        Assert.Equal("Table", refusal.ParamName);
    }

    [Fact(DisplayName = "the same bad node added with MigrationBuilder.Add is refused when the builder renders it")]
    public void Add_does_not_skip_the_rules()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance).Add(new SetComment("t", null, ""));

        var refusal = Assert.Throws<ArgumentException>(() => builder.Render(PostgresProvider.Instance));

        Assert.Equal("Text", refusal.ParamName);
    }

    [Fact(DisplayName = "a good hand-built node with a prior, a removal and a column passes both checks on PostgreSQL")]
    public void A_good_node_passes()
    {
        foreach (var node in new[]
                 {
                     new SetComment("t", null, "x") { Prior = PriorComment.Absent },
                     new SetComment("t", "c", null) { Prior = new PriorComment("old") },
                     new SetComment("t", "c", " "),
                 })
        {
            DdlCompiler.Validate(node, PostgresProvider.Instance);
            Assert.Single(DdlCompiler.Compile(node, PostgresProvider.Instance));
        }
    }

    [Fact(DisplayName = "a table or column name over the 63 bytes PostgreSQL keeps is refused by name, counted in UTF-8 bytes; 63 bytes pass")]
    public void A_long_addressed_name_is_refused_on_postgres()
    {
        var sixtyThree = new string('t', 63);
        var sixtyFour = new string('t', 64);
        var multibyte = new string('é', 32);

        DdlCompiler.Validate(new SetComment(sixtyThree, null, "x"), PostgresProvider.Instance);
        DdlCompiler.Validate(new SetComment("t", sixtyThree, "x"), PostgresProvider.Instance);
        var table = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(new SetComment(sixtyFour, null, "x"), PostgresProvider.Instance));
        var column = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(new SetComment("t", sixtyFour, "x"), PostgresProvider.Instance));
        var bytes = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(new SetComment(multibyte, null, null), PostgresProvider.Instance));

        Assert.Equal("table", table.Kind);
        Assert.Equal(sixtyFour, table.Name);
        Assert.Equal(64, table.Bytes);
        Assert.Equal(63, table.Limit);
        Assert.Equal("column", column.Kind);
        Assert.Equal(64, bytes.Bytes);
    }

    [Fact(DisplayName = "SQLite states no identifier limit, so a long name there meets the capability refusal and not the length one")]
    public void A_long_name_on_sqlite_is_a_capability_refusal()
    {
        var refusal = Assert.Throws<CapabilityNotSupportedException>(
            () => DdlCompiler.Validate(new SetComment(new string('t', 64), "c", "x"), SqliteProvider.Instance));

        Assert.Equal(Capability.ObjectComment, refusal.Capability);
    }
}
