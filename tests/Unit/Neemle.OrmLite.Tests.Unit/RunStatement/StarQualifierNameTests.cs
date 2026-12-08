using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// ORML-383 (ORML-290 FULL round 2): the serializer writes a Star qualifier bare when it is a lowercase plain name, so a
/// reserved word there reads as grammar (distinct.*, from.*); the guard holds it to the rule of every bare name. A
/// qualifier the serializer quotes (any capital letter) is a name whatever it spells. The owner of a ColumnRef is the
/// name the serializer writes before the dot, so it is an alias or a table, never a literal or an expression.
/// </summary>
public sealed class StarQualifierNameTests
{
    private static readonly (string Where, ISqlProvider Provider)[] Sites =
    [
        ("context", PostgresProvider.Instance), ("unit", PostgresProvider.Instance), ("context", SqliteProvider.Instance),
    ];

    public static TheoryData<string> Words => new() { "select", "distinct", "from", "where", "user" };

    [Theory(DisplayName = "ORML-383 a Star qualifier written bare that is a reserved word is refused by member, in a Node and in a compiled Statement")]
    [MemberData(nameof(Words))]
    public async Task A_bare_reserved_qualifier_is_refused(string word)
    {
        Node tree = new Select([new Star(word)], new TableRef("t"));

        foreach (var (where, provider) in Sites)
        {
            await using var open = await OpenTarget.OpenAsync(where, provider);

            var node = Sync.Throws<ArgumentException>(() => open.Target.RowsAsync(tree, _ => 1));
            Assert.Equal("statement", node.ParamName);
            Assert.Contains("Star.Qualifier is a reserved word", node.Message, StringComparison.Ordinal);

            var compiled = StatementCompiler.Compile(tree, provider, StatementKind.Read);
            Assert.Contains("not compiled by the library",
                Sync.Throws<ArgumentException>(() => open.Target.ScalarAsync<int>(compiled)).Message, StringComparison.Ordinal);
            Assert.Empty(open.Store.Commands);
        }
    }

    [Theory(DisplayName = "ORML-383 a Star qualifier that is a plain alias, or one the serializer quotes, runs (positive control)")]
    [InlineData("o")]
    [InlineData("order_1")]
    [InlineData("Select")]
    [InlineData("DISTINCT")]
    [InlineData("from x")]
    public async Task A_plain_or_quoted_qualifier_runs(string qualifier)
    {
        Node tree = new Select([new Star(qualifier)], new TableRef("t"));

        foreach (var (where, provider) in Sites)
        {
            await using var open = await OpenTarget.OpenAsync(where, provider);

            await open.Target.RowsAsync(tree, _ => 1);
            await open.Target.RowsAsync(StatementCompiler.Compile(tree, provider, StatementKind.Read), _ => 1);

            Assert.Equal(2, open.Store.Commands.Count);
        }
    }

    [Theory(DisplayName = "ORML-383 the owner of a ColumnRef is an alias or a table: another node is refused by member, an alias and a table run")]
    [InlineData("int")]
    [InlineData("string")]
    [InlineData("decimal")]
    [InlineData("null")]
    public async Task A_column_owner_is_a_name_node(string owner)
    {
        Node literal = owner switch
        {
            "int" => new IntLit(1),
            "string" => new StringLit("o"),
            "decimal" => new DecimalLit(1.5m),
            _ => new NullLit(),
        };
        Node tree = new Select([new ColumnRef("c", literal)], new TableRef("t"));

        foreach (var (where, provider) in Sites)
        {
            await using var open = await OpenTarget.OpenAsync(where, provider);

            var node = Sync.Throws<ArgumentException>(() => open.Target.ScalarAsync<int>(tree));
            Assert.Contains("ColumnRef.Owner is not a name node", node.Message, StringComparison.Ordinal);
            Assert.Contains(literal.Name, node.Message, StringComparison.Ordinal);
            Assert.Empty(open.Store.Commands);

            foreach (var name in new Node[] { new AliasRef("o"), new TableRef("t") })
            {
                var named = new Select([new ColumnRef("c", name)], new TableRef("t", "o"));
                await open.Target.ScalarAsync<int>(named);
            }
            Assert.Equal(2, open.Store.Commands.Count);
        }
    }
}
