using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// ORML-382: a null NodeList or a null required Node slot of a library node is refused by owner and member, with the
// parameter name "statement"; a refusal in the tree is what ExecuteAsync reports, whatever the kind of the root.
public sealed class NullSlotRefusalTests
{
    public static TheoryData<string> Places => ["context", "unit"];

    [Theory(DisplayName = "ORML-382 AC2 a null Node given to a member reports the parameter statement")]
    [MemberData(nameof(Places))]
    public async Task A_null_node_is_named_statement(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var target = open.Target;

        Assert.Equal("statement", Sync.Throws<ArgumentNullException>(() => target.ExecuteAsync((Node)null!)).ParamName);
        Assert.Equal("statement", Sync.Throws<ArgumentNullException>(() => target.ScalarAsync<int>((Node)null!)).ParamName);
        Assert.Equal("statement", Sync.Throws<ArgumentNullException>(() => target.RowsAsync((Node)null!, _ => 1)).ParamName);
        Assert.Empty(open.Store.Commands);
    }

    [Theory(DisplayName = "ORML-382 AC2 ExecuteAsync of a read root that holds a refusal reports the refusal, not the kind")]
    [MemberData(nameof(Places))]
    public async Task Execute_reports_the_refusal_of_a_read_root(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);
        var opened = open.Store.Opened;
        var write = StatementTrees.Delete();
        var cases = new (Node Tree, string Member)[]
        {
            (new Select([new AliasRef("bad name"), write]), "AliasRef.Alias"),
            (new Select([new Where(null!), write]), "Where.Terms"),
            (new Select([new CaseWhen(null!, new IntLit(1)), write]), "CaseWhen.Condition"),
            (new Select([new CaseWhen(new BoolLit(true), null!), write]), "CaseWhen.Result"),
        };

        foreach (var (tree, member) in cases)
        {
            // twice: the second read of the same node type comes from the cache of its slots
            for (var round = 0; round < 2; round++)
            {
                var error = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(tree));
                Assert.Equal("statement", error.ParamName);
                Assert.Contains(member, error.Message, StringComparison.Ordinal);
                Assert.DoesNotContain("takes a statement that writes", error.Message, StringComparison.Ordinal);
            }
        }

        Assert.Empty(open.Store.Commands);
        Assert.Equal(opened, open.Store.Opened);
    }

    [Theory(DisplayName = "ORML-382 AC1 a null node inside a list is refused by owner; a null optional node runs")]
    [MemberData(nameof(Places))]
    public async Task A_null_in_a_list_is_refused_and_an_optional_null_runs(string where)
    {
        await using var open = await OpenTarget.OpenAsync(where);

        var error = Sync.Throws<ArgumentException>(() => open.Target.ScalarAsync<int>(new Select([null!])));
        Assert.Equal("statement", error.ParamName);
        Assert.Contains("Select holds a null node", error.Message, StringComparison.Ordinal);
        Assert.Empty(open.Store.Commands);

        await open.Target.ScalarAsync<int>(new Select([new CaseWhen(new BoolLit(true), new IntLit(1))]));
        Assert.Single(open.Store.Commands);
    }

    [Fact(DisplayName = "ORML-382 AC1 the public compiler refuses a null slot by owner and member, naming the tree")]
    public void The_compiler_names_a_null_slot()
    {
        var provider = Postgres.PostgresProvider.Instance;

        foreach (var tree in new Node[] { new Select(null!), new Select([new CaseWhen(null!, new IntLit(1))]) })
        {
            var error = Assert.Throws<ArgumentException>(() => StatementCompiler.Compile(tree, provider, StatementKind.Read));
            Assert.Equal("tree", error.ParamName);
            Assert.Contains("holds a null node", error.Message, StringComparison.Ordinal);
        }
    }
}
