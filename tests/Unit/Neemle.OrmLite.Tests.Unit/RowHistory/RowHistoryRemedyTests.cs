namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryRemedyTests
{
    private const string Property = "OrmLiteRowHistory";

    private const string Attribute = "History = RowHistoryMode.Trigger";

    private static string Message(string history, string? property) =>
        HistoryGeneratorRun.Run(HistoryGeneratorRun.Entity(history), property).Diagnostics
            .Single(d => d.Id == "ORMLITE066").GetMessage();

    [Theory(DisplayName = "ORML-619 H2 ORMLITE066 for a mode written on the attribute gives the attribute remedy only, as the attribute wins over the build property")]
    [InlineData(", History = RowHistoryMode.Off", null)]
    [InlineData(", History = RowHistoryMode.Orm", null)]
    [InlineData(", History = RowHistoryMode.Off", "Trigger")]
    [InlineData(", History = RowHistoryMode.Orm", "Off")]
    public void An_attribute_mode_names_the_attribute(string history, string? property)
    {
        var message = Message(history, property);

        Assert.Contains(Attribute, message, StringComparison.Ordinal);
        Assert.DoesNotContain(Property, message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-619 H2 ORMLITE066 for a mode that came from the build property names the property and the attribute override")]
    [InlineData("Off")]
    [InlineData("Orm")]
    public void A_property_mode_names_the_property(string property)
    {
        var message = Message("", property);

        Assert.Contains(Property, message, StringComparison.Ordinal);
        Assert.Contains(Attribute, message, StringComparison.Ordinal);
    }
}
