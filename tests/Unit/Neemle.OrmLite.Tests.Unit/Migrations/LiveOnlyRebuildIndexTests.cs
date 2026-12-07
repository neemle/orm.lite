using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-412 S6 on the Unit tier (no engine runs), by the ARCH ruling (ADR b40c51bd, version 3, amendment A): the
// live-only conversion node has no Method and always rebuilds a UNIQUE b-tree index over its key terms, which an
// inverted index cannot be. So there is no value to copy; the invariant is pinned on both PostgreSQL construction
// sites instead, and the shape of the node, so that a member added to it later is a deliberate change that meets
// the ruling.
public sealed class LiveOnlyRebuildIndexTests
{
    public static TheoryData<bool, bool, string> Conversions => new()
    {
        { false, false, "live" },
        { false, true, "live" },
        { true, false, "total" },
        { true, true, "total" },
    };

    private static ConvertToLiveOnlyIndex Conversion(bool revert, bool declared, params Node[] terms) =>
        new("t", NodeList.Of(terms), "deleted_at", "total", "live", declared, "v1", revert);

    private static IEnumerable<CreateIndex> IndexesOf(Node node) =>
        (node as CreateIndex is { } index ? [index] : Enumerable.Empty<CreateIndex>())
            .Concat(node.Children().SelectMany(IndexesOf));

    [Theory(DisplayName = "S6 AC1 the PostgreSQL rebuild is a unique b-tree index: no method, no refusal, no USING")]
    [MemberData(nameof(Conversions))]
    public void Postgres_rebuild_is_a_unique_btree_index(bool revert, bool declared, string rebuilt)
    {
        var lowered = PostgresLowering.Lower(Conversion(revert, declared, new ColumnRef("k")));

        var created = IndexesOf(lowered).ToList();
        Assert.NotEmpty(created);
        foreach (var index in created)
        {
            Assert.Equal(rebuilt, index.Index);
            Assert.True(index.Unique);
            Assert.Equal(default, index.Method);
            Assert.False(index.Method.IsInverted);
            Assert.Null(index.Refusal());
            var text = new PostgresSerializer().Serialize(index).Text;
            Assert.StartsWith("CREATE UNIQUE INDEX", text, StringComparison.Ordinal);
            Assert.DoesNotContain("USING", text, StringComparison.Ordinal);
        }
    }

    [Theory(DisplayName = "S6 AC1 a lowered key term keeps the rebuild a unique b-tree index")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lowered_key_term_stays_a_btree_expression(bool revert)
    {
        Node lowered = new Call(Fn.Lower, [new ColumnRef("k")]);

        var lowering = PostgresLowering.Lower(Conversion(revert, false, lowered));

        var created = Assert.IsType<CreateIndex>(IndexesOf(lowering).First());
        Assert.True(created.Unique);
        Assert.False(created.Method.IsInverted);
        Assert.Contains("lower(", new PostgresSerializer().Serialize(created).Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S6 AC2 the live-only node keeps its eight positional members and has no Method member")]
    public void The_node_has_no_method()
    {
        var members = typeof(ConvertToLiveOnlyIndex)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(p => p.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            ["KeyTerms", "LiveIndex", "LiveIsDeclared", "Revert", "SoftColumn", "Table", "TotalIndex", "Version"],
            members);
        Assert.Null(typeof(ConvertToLiveOnlyIndex).GetProperty("Method"));
    }
}
