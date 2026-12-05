using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-398: the names a comment op or a comment read addresses, and the prior text, hold no NUL and no lone surrogate
// (the shared TextDefects through NameRules); a valid surrogate pair is text. The held classes of the ORML-283 review
// pin one case each; this class covers every slot, both defects and both providers.
public sealed class CommentNameTextTests
{
    public static TheoryData<string, string> Defects => new()
    {
        { "a NUL", "a\0b" },
        { "a NUL at the start", "\0ab" },
        { "a lone high surrogate", "a\uD800b" },
        { "a lone low surrogate", "a\uDC00b" },
        { "a high surrogate at the end", "ab\uD83D" },
    };

    [Theory(DisplayName = "the builder refuses a table or column name holding a NUL or a lone surrogate, by the "
        + "parameter name")]
    [MemberData(nameof(Defects))]
    public void The_builder_refuses_the_names(string why, string name)
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);

        var table = Assert.ThrowsAny<ArgumentException>(() => { builder.SetTableComment(name, "x"); });
        var onColumn = Assert.ThrowsAny<ArgumentException>(() => { builder.SetColumnComment(name, "c", "x"); });
        var column = Assert.ThrowsAny<ArgumentException>(() => { builder.SetColumnComment("docs", name, "x"); });

        Assert.Equal("table", table.ParamName);
        Assert.Equal("table", onColumn.ParamName);
        Assert.Equal("column", column.ParamName);
        Assert.Empty(builder.Nodes);
        Assert.DoesNotContain('\0', table.Message);
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Theory(DisplayName = "the builder refuses a prior text holding a NUL or a lone surrogate, by the parameter name "
        + "previous or text")]
    [MemberData(nameof(Defects))]
    public void The_builder_refuses_the_prior_text(string why, string text)
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);

        var previous = Assert.ThrowsAny<ArgumentException>(
            () => { builder.SetTableComment("docs", "x", new PriorComment(text)); });
        var was = Assert.ThrowsAny<ArgumentException>(() => { PriorComment.Was(text); });

        Assert.Equal("previous", previous.ParamName);
        Assert.Equal("text", was.ParamName);
        Assert.Empty(builder.Nodes);
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Theory(DisplayName = "a hand-built comment node with such a name or prior text is refused by Validate and "
        + "Compile on both providers")]
    [MemberData(nameof(Defects))]
    public void A_hand_built_node_is_refused_everywhere(string why, string text)
    {
        (SetComment Node, string Field)[] cases =
        [
            (new SetComment(text, null, "x"), "Table"),
            (new SetComment(text, "c", "x"), "Table"),
            (new SetComment("docs", text, "x"), "Column"),
            (new SetComment("docs", null, "x") { Prior = new PriorComment(text) }, "Prior"),
        ];

        foreach (var (node, field) in cases)
        foreach (ISqlProvider provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            var validate = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(node, provider));
            var compile = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(node, provider));

            Assert.Equal(field, validate.ParamName);
            Assert.Equal(field, compile.ParamName);
        }
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Theory(DisplayName = "the catalog reads refuse a table or column name holding a NUL or a lone surrogate before "
        + "any command")]
    [MemberData(nameof(Defects))]
    public async Task The_catalog_reads_send_no_command(string why, string name)
    {
        var database = new FakeDatabase();
        var catalog = new PostgresCatalog(PostgresProvider.Instance, new FakeConnection(database));

        var table = await Assert.ThrowsAnyAsync<ArgumentException>(() => catalog.TableCommentAsync(name));
        var columnTable = await Assert.ThrowsAnyAsync<ArgumentException>(() => catalog.ColumnCommentAsync(name, "c"));
        var column = await Assert.ThrowsAnyAsync<ArgumentException>(() => catalog.ColumnCommentAsync("docs", name));

        Assert.Equal("table", table.ParamName);
        Assert.Equal("table", columnTable.ParamName);
        Assert.Equal("column", column.ParamName);
        Assert.Empty(database.Executed);
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Fact(DisplayName = "a table or column name with a whole surrogate pair is a name: the builder accepts it and the "
        + "catalog sends the read")]
    public async Task A_valid_pair_in_a_name_is_accepted()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance).SetColumnComment("docs😀", "c😀", "x");
        var database = new FakeDatabase();
        var catalog = new PostgresCatalog(PostgresProvider.Instance, new FakeConnection(database));

        await catalog.TableCommentAsync("docs😀");
        await catalog.ColumnCommentAsync("docs😀", "c😀");

        Assert.Single(builder.Nodes);
        Assert.Equal(2, database.Executed.Count);
    }

    [Fact(DisplayName = "NameRules.Text refuses null as a null argument and names the defect without repeating the "
        + "text")]
    public void The_text_rule_names_the_member()
    {
        var none = Assert.Throws<ArgumentNullException>(() => NameRules.Text("member", null));
        var nul = Assert.Throws<ArgumentException>(() => NameRules.Text("member", "a\0b"));
        var half = Assert.Throws<ArgumentException>(() => NameRules.Text("member", "a\uD800b"));

        Assert.Equal("member", none.ParamName);
        Assert.Equal("member", nul.ParamName);
        Assert.Equal("member", half.ParamName);
        Assert.DoesNotContain('\0', nul.Message);
        Assert.DoesNotContain('\uD800', half.Message);
        NameRules.Text("member", "ok 😀");
    }
}
