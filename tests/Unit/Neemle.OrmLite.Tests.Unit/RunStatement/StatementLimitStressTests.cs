using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// ORML-377 AC4: the check neither recurses nor expands. Every row here ends the test host or does not finish when the
// bound is missing or walks on past the first excess, so these rows stay out of any run against a broken bound.
public sealed class StatementLimitStressTests
{
    private static readonly Dictionary<string, (string Limit, Func<Node> Term)> Shapes = new(StringComparer.Ordinal)
    {
        ["chain of 400000 levels"] = ("deeper than 1000 levels",
            () => StatementLimitTrees.Wrapped(new BoolLit(true), 400_000, n => new Not(n))),
        ["And(n, n) nested 60 levels"] = ("more than 1000000 nodes", () => StatementLimitTrees.Shared(60)),
        ["array containment nested 60 levels"] = ("more than 1000000 nodes",
            () => StatementLimitTrees.Wrapped(
                new ColumnRef("d"), 60, n => new JsonArrayContainsString(n, new StringLit("k"), new StringLit("v")))),
    };

    public static TheoryData<string> Names => [.. Shapes.Keys];

    [Theory(DisplayName = "ORML-377 AC4 every entry point refuses the tree and the host stays up")]
    [MemberData(nameof(Names))]
    public async Task Every_entry_point_refuses(string name)
    {
        var (limit, term) = Shapes[name];
        var write = StatementLimitTrees.DeleteOf(term());
        var schema = StatementLimitTrees.TableOf(term());
        await using var open = await OpenTarget.OpenAsync("context");

        foreach (var error in new[]
        {
            Assert.Throws<ArgumentException>(
                () => StatementCompiler.Compile(write, PostgresProvider.Instance, StatementKind.Write)),
            Assert.Throws<ArgumentException>(
                () => StatementCompiler.Compile(schema, PostgresProvider.Instance, StatementKind.Write)),
            Assert.Throws<ArgumentException>(() => StatementCompiler.RequiredBy(write)),
        })
        {
            Assert.Equal("tree", error.ParamName);
            Assert.Contains(limit, error.Message, StringComparison.Ordinal);
        }

        var typed = Sync.Throws<ArgumentException>(() => open.Target.ExecuteAsync(write));
        Assert.Equal("statement", typed.ParamName);
        Assert.Contains(limit, typed.Message, StringComparison.Ordinal);
        Assert.Empty(open.Store.Commands);
    }
}
