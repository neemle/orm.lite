using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class InventoryLineGrammarTests
{
    private const string Row = SampleInventory.Feature;

    [Fact(DisplayName = "a row of each kind is admitted, with LF or CRLF and with or without the last line end")]
    public void The_admitted_line_forms_parse()
    {
        var text = SampleInventory.Text(SampleInventory.Provider, Row, SampleInventory.ExceptionRow);
        Assert.Equal(3, CapabilityInventory.Parse(text).Count);
        Assert.Equal(3, CapabilityInventory.Parse(text.TrimEnd('\n')).Count);
        Assert.Equal(3, CapabilityInventory.Parse(text.Replace("\n", "\r\n")).Count);
    }

    [Theory(DisplayName = "G0: a missing header, an empty line and a CR outside a line end are refused")]
    [InlineData("")]
    [InlineData(Row)]
    [InlineData("id\tkind\n")]
    [InlineData(CapabilityInventory.Header + "\n\n")]
    [InlineData(CapabilityInventory.Header + "\n\n" + Row)]
    [InlineData(CapabilityInventory.Header + "\r" + Row)]
    [InlineData(CapabilityInventory.Header + "\n" + Row + "\r")]
    [InlineData(CapabilityInventory.Header + "\n" + Row + "\r\r\n")]
    public void A_malformed_file_is_refused(string text) => SampleInventory.Refused("G0", text);

    [Theory(DisplayName = "G0: a row is eight filled cells without outer spaces or control characters")]
    [InlineData(Row + "\t-")]
    [InlineData("feature.sample\tfeature\tA sample\tdemo/README.md#b\t-\tExample.Sample\t-")]
    [InlineData("feature.sample\tfeature\t\tdemo/README.md#b\t-\tExample.Sample\t-\t-")]
    [InlineData("feature.sample\tfeature\t A sample\tdemo/README.md#b\t-\tExample.Sample\t-\t-")]
    [InlineData("feature.sample\tfeature\tA sample \tdemo/README.md#b\t-\tExample.Sample\t-\t-")]
    [InlineData("feature.sample\tfeature\tA\u0001sample\tdemo/README.md#b\t-\tExample.Sample\t-\t-")]
    public void A_malformed_row_is_refused(string row) => SampleInventory.Refused("G0", SampleInventory.Text(row));
}
