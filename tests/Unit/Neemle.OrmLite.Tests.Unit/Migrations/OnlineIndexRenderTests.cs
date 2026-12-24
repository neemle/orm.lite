using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class OnlineIndexRenderTests
{
    private static readonly CreateIndex Plain = new("ix", "t", [new ColumnRef("a")]);

    private static readonly Where Open = new([new Compare(CompareOp.Greater, new ColumnRef("n"), new IntLit(0))]);

    private static CreateIndex Shape(string name) =>
        name switch
        {
            "plain" => Plain,
            "unique" => Plain with { Unique = true },
            "terms" => Plain with
            {
                Terms = NodeList.Of([IndexTerm.LowerOf("a").ToNode(), IndexTerm.Desc("b").ToNode()]),
            },
            "filtered" => Plain with { Where = Open },
            _ => Plain with { Method = IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment), Where = Open },
        };

    [Theory(DisplayName = "PostgreSQL writes a concurrent index with CONCURRENTLY before IF NOT EXISTS")]
    [InlineData("plain", "CREATE INDEX CONCURRENTLY IF NOT EXISTS \"ix\" ON \"t\" (\"a\")")]
    [InlineData("unique", "CREATE UNIQUE INDEX CONCURRENTLY IF NOT EXISTS \"ix\" ON \"t\" (\"a\")")]
    [InlineData("terms", "CREATE INDEX CONCURRENTLY IF NOT EXISTS \"ix\" ON \"t\" (lower(\"a\"), \"b\" DESC)")]
    [InlineData("filtered", "CREATE INDEX CONCURRENTLY IF NOT EXISTS \"ix\" ON \"t\" (\"a\") WHERE \"n\" > 0")]
    [InlineData(
        "inverted",
        "CREATE INDEX CONCURRENTLY IF NOT EXISTS \"ix\" ON \"t\" USING gin (\"a\" jsonb_path_ops) WHERE \"n\" > 0")]
    public void Concurrent_text(string shape, string expected)
    {
        var statement = Assert.Single(
            DdlCompiler.Compile(Shape(shape) with { Concurrently = true }, PostgresProvider.Instance));

        Assert.Equal(expected, statement.Text);
        Assert.Equal(StatementKind.Ddl, statement.Kind);
    }

    [Theory(DisplayName = "without the opt-in the text is the blocking build")]
    [InlineData("plain")]
    [InlineData("unique")]
    [InlineData("terms")]
    [InlineData("filtered")]
    [InlineData("inverted")]
    public void Plain_text_has_no_keyword(string shape)
    {
        var plain = new PostgresSerializer().Serialize(Shape(shape)).Text;
        var concurrent = new PostgresSerializer().Serialize(Shape(shape) with { Concurrently = true }).Text;

        Assert.DoesNotContain("CONCURRENTLY", plain, StringComparison.Ordinal);
        Assert.Equal(plain, concurrent.Replace(" CONCURRENTLY", "", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a serializer with no concurrent build refuses it by name and writes the plain index as before")]
    public void A_serializer_without_the_build_refuses()
    {
        var refusal = Assert.Throws<NotSupportedException>(
            () => new SqliteSerializer().Serialize(Plain with { Concurrently = true }));

        Assert.Contains("SqliteSerializer", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("index 'ix' on table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("\"ix\" ON \"t\" (\"a\")", new SqliteSerializer().Serialize(Plain).Text, StringComparison.Ordinal);
    }
}
