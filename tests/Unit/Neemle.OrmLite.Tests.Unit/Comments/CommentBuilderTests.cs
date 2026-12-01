using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-283: the four builder members, what each appends and what each refuses before any node is added.
public sealed class CommentBuilderTests
{
    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    [Fact(DisplayName = "SetTableComment appends one SetComment with no column and no prior, and returns the builder")]
    public void A_table_comment_is_one_node()
    {
        var builder = Builder();

        var returned = builder.SetTableComment("docs", "the documents");

        Assert.Same(builder, returned);
        var node = Assert.IsType<SetComment>(Assert.Single(builder.Nodes));
        Assert.Equal("docs", node.Table);
        Assert.Null(node.Column);
        Assert.Equal("the documents", node.Text);
        Assert.Null(node.Prior);
    }

    [Fact(DisplayName = "SetColumnComment appends one SetComment naming the column, with no prior")]
    public void A_column_comment_is_one_node()
    {
        var builder = Builder();

        var returned = builder.SetColumnComment("docs", "title", "the title");

        Assert.Same(builder, returned);
        Assert.Equal(new SetComment("docs", "title", "the title"), Assert.Single(builder.Nodes));
    }

    [Fact(DisplayName = "a null text removes: the node carries a null text, for a table and for a column")]
    public void Null_removes()
    {
        var builder = Builder().SetTableComment("docs", null).SetColumnComment("docs", "title", null);

        Assert.Equal(
            [new SetComment("docs", null, null), new SetComment("docs", "title", null)],
            builder.Nodes);
    }

    [Fact(DisplayName = "a prior is carried on the node: PriorComment.Absent means known to have none, Was(text) means known to read the text")]
    public void A_prior_is_carried()
    {
        var builder = Builder()
            .SetTableComment("docs", "new", PriorComment.Absent)
            .SetTableComment("docs", null, PriorComment.Was("old"))
            .SetColumnComment("docs", "title", "new", PriorComment.Absent)
            .SetColumnComment("docs", "title", null, PriorComment.Was("old"));

        Assert.Equal(
            [
                new SetComment("docs", null, "new") { Prior = PriorComment.Absent },
                new SetComment("docs", null, null) { Prior = new PriorComment("old") },
                new SetComment("docs", "title", "new") { Prior = PriorComment.Absent },
                new SetComment("docs", "title", null) { Prior = new PriorComment("old") },
            ],
            builder.Nodes);
    }

    [Fact(DisplayName = "a node with a prior and a node without are not equal, and neither are a table and a column op of the same text")]
    public void Equality_covers_every_part()
    {
        var plain = new SetComment("docs", null, "x");

        Assert.NotEqual(plain, plain with { Prior = PriorComment.Absent });
        Assert.NotEqual(plain with { Prior = PriorComment.Absent }, plain with { Prior = PriorComment.Was("y") });
        Assert.NotEqual(plain, new SetComment("docs", "c", "x"));
        Assert.NotEqual(new SetComment("docs", "c", "x"), new SetComment("docs", "d", "x"));
        Assert.NotEqual(new SetComment("docs", "c", "x"), new SetComment("other", "c", "x"));
        Assert.Equal(new SetComment("docs", "c", "x") { Prior = PriorComment.Absent }, new SetComment("docs", "c", "x") { Prior = PriorComment.Absent });
    }

    public static TheoryData<string, Action<MigrationBuilder>, Type, string> Refusals => new()
    {
        { "null table", b => b.SetTableComment(null!, "x"), typeof(ArgumentNullException), "table" },
        { "empty table", b => b.SetTableComment("", "x"), typeof(ArgumentException), "table" },
        { "null table, column op", b => b.SetColumnComment(null!, "c", "x"), typeof(ArgumentNullException), "table" },
        { "empty table, column op", b => b.SetColumnComment("", "c", "x"), typeof(ArgumentException), "table" },
        { "null column", b => b.SetColumnComment("t", null!, "x"), typeof(ArgumentNullException), "column" },
        { "empty column", b => b.SetColumnComment("t", "", "x"), typeof(ArgumentException), "column" },
        { "empty text, table", b => b.SetTableComment("t", ""), typeof(ArgumentException), "comment" },
        { "empty text, column", b => b.SetColumnComment("t", "c", ""), typeof(ArgumentException), "comment" },
        { "NUL text, table", b => b.SetTableComment("t", "a\0b"), typeof(ArgumentException), "comment" },
        { "NUL text, column", b => b.SetColumnComment("t", "c", "a\0b"), typeof(ArgumentException), "comment" },
        { "NUL text, table with prior", b => b.SetTableComment("t", "a\0b", PriorComment.Absent), typeof(ArgumentException), "comment" },
        { "empty text, column with prior", b => b.SetColumnComment("t", "c", "", PriorComment.Absent), typeof(ArgumentException), "comment" },
        { "null prior, table", b => b.SetTableComment("t", "x", null!), typeof(ArgumentNullException), "previous" },
        { "null prior, column", b => b.SetColumnComment("t", "c", "x", null!), typeof(ArgumentNullException), "previous" },
        { "hand-built prior with empty text, table", b => b.SetTableComment("t", "x", new PriorComment("")), typeof(ArgumentException), "previous" },
        { "hand-built prior with NUL, column", b => b.SetColumnComment("t", "c", "x", new PriorComment("a\0")), typeof(ArgumentException), "previous" },
        { "empty table with a prior", b => b.SetTableComment("", "x", PriorComment.Absent), typeof(ArgumentException), "table" },
        { "empty column with a prior", b => b.SetColumnComment("t", "", "x", PriorComment.Absent), typeof(ArgumentException), "column" },
    };

    [Theory(DisplayName = "each member refuses a missing name, an empty or NUL text and a bad prior by the parameter's name, and adds no node")]
    [MemberData(nameof(Refusals))]
    public void Refused_before_any_node(string why, Action<MigrationBuilder> call, Type expected, string parameter)
    {
        var builder = Builder().SetTableComment("kept", "one");

        var refusal = Assert.ThrowsAny<ArgumentException>(() => call(builder));

        Assert.Equal(expected, refusal.GetType());
        Assert.Equal(parameter, refusal.ParamName);
        Assert.Contains(parameter, refusal.Message, StringComparison.Ordinal);
        Assert.True(builder.Nodes.Count == 1, why);
    }

    [Fact(DisplayName = "whitespace-only text, a long text and text with a quote are texts")]
    public void Odd_text_is_a_text()
    {
        var builder = Builder()
            .SetTableComment("t", " ")
            .SetTableComment("t", new string('x', 10_000))
            .SetTableComment("t", "it's");

        Assert.Equal(3, builder.Nodes.Count);
    }

    [Fact(DisplayName = "PriorComment.Absent holds no text and Was keeps its text; Was refuses null, empty and a NUL character by the name text")]
    public void The_prior_type()
    {
        Assert.Null(PriorComment.Absent.Text);
        Assert.Equal("old", PriorComment.Was("old").Text);
        Assert.Equal(PriorComment.Was("old"), new PriorComment("old"));
        Assert.Equal(PriorComment.Absent, new PriorComment((string?)null));
        Assert.NotEqual(PriorComment.Absent, PriorComment.Was("old"));
        foreach (var bad in new string?[] { null, "", "a\0b" })
            Assert.Equal("text", Assert.ThrowsAny<ArgumentException>(() => PriorComment.Was(bad!)).ParamName);
    }

    [Fact(DisplayName = "the builder has exactly four comment members with exactly these parameter lists, so a statement-text overload cannot be added unnoticed")]
    public void The_surface_is_pinned()
    {
        var found = typeof(MigrationBuilder)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.Name.Contains("Comment", StringComparison.Ordinal))
            .Select(m => m.Name + "(" + string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name)) + ") : " + m.ReturnType.Name)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                "SetColumnComment(String table, String column, String comment) : MigrationBuilder",
                "SetColumnComment(String table, String column, String comment, PriorComment previous) : MigrationBuilder",
                "SetTableComment(String table, String comment) : MigrationBuilder",
                "SetTableComment(String table, String comment, PriorComment previous) : MigrationBuilder",
            ],
            found);
    }
}
