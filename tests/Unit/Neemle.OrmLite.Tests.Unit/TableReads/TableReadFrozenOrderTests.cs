// Origin (803 provenance): (ORML-291, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.TableReads;

public sealed class TableReadFrozenOrderTests
{
    [Fact]
    public async Task Capturing_a_stream_freezes_its_order()
    {
        var columns = new[] { new ScriptColumn("id", "integer") };
        await using var open = await OpenTable.OpenAsync(
            "sqlite", "context",
            TableScripts.For("sqlite", "items", columns));

        var order = new[] { new TableOrder("id") };
        var stream = open.Context.StreamTableAsync(
            "items", new TableReadOptions { OrderBy = order });

        order[0] = new TableOrder("id", Descending: true);

        await foreach (var row in stream)
        {
            _ = row;
        }

        var command = Assert.Single(
            open.Store.Commands, c => TableScripts.IsData(c.Text));
        Assert.Contains(
            "\"id\" ASC NULLS LAST",
            command.Text,
            StringComparison.Ordinal);
    }
}
