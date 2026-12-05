using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// ORML-376 (section 803 FULL, F6-A8): the names of a node are read on every compile, once per node of the tree, so
// reading them allocates nothing.
public sealed class NameRulesWrittenAllocationTests
{
    [Fact(DisplayName = "reading the quoted names of a node allocates no memory, and names the table and the column")]
    public void Written_allocates_nothing()
    {
        Node[] nodes =
        [
            new ColumnRef("a"), new TableRef("t", "x"), new DeleteData("t", "c", [new IntLit(1)]),
            new Aliased(new IntLit(1), "z"), new UpdateData("t", [], new BoolLit(true)),
        ];
        foreach (var node in nodes) NameRules.Written(node, out _, out _);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
            foreach (var node in nodes)
                NameRules.Written(node, out _, out _);

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(2, NameRules.Written(nodes[2], out var table, out var column));
        Assert.Equal((("table", "t"), ("column", "c")), (table, column));
        Assert.Equal(0, NameRules.Written(new IntLit(1), out _, out _));
    }
}
