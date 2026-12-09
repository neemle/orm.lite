using System;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

[Trait("Provenance", "ORML-377 FULL round 1")]
public sealed class StatementLimitWriteBudgetTests
{
    [Fact]
    public void Copy_rows_counts_its_projection_and_target_columns()
    {
        Node term = new BoolLit(true);
        for (var level = 0; level < 18; level++)
            term = new And(term, term);

        var tree = new SqliteCopyRows("source_table", "target_table", [term]);

        var error = Assert.Throws<ArgumentException>(() =>
        {
            StatementCompiler.RequiredBy(tree);
        });
        Assert.Equal("tree", error.ParamName);
        Assert.Contains("more than 1000000 nodes", error.Message);
    }
}
