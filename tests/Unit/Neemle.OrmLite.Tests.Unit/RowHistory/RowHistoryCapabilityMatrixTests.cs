using static Neemle.OrmLite.Tests.Unit.RowHistory.HistoryGeneratorRun;

namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryCapabilityMatrixTests
{
    private const string Off = ", History = RowHistoryMode.Off";

    private const string Orm = ", History = RowHistoryMode.Orm";

    private const string TriggerMember = ", History = RowHistoryMode.Trigger";

    private static string[] Needs(string history, string? property, params string[] none)
    {
        var run = Run(Entity(history), property, "p", ("p", Manifest(none)));
        return [.. run.Diagnostics.Where(d => d.Id == "ORMLITE015").Select(Capability)];
    }

    private static string Capability(Microsoft.CodeAnalysis.Diagnostic d)
    {
        var text = d.GetMessage();
        var start = text.IndexOf("needs the ", StringComparison.Ordinal) + "needs the ".Length;
        return text[start..text.IndexOf(" capability", StringComparison.Ordinal)];
    }

    [Theory(DisplayName = "ORML-175 AC3 a Trigger entity needs RowHistoryTriggers and ObjectMarker, each reported once for a provider that declares it None")]
    [InlineData("", null, "RowHistoryTriggers", "RowHistoryTriggers")]
    [InlineData("", null, "ObjectMarker", "ObjectMarker")]
    [InlineData("", null, "RowHistoryTriggers ObjectMarker", "ObjectMarker RowHistoryTriggers")]
    [InlineData("", null, "JsonDocument RowLock", "")]
    [InlineData(TriggerMember, null, "RowHistoryTriggers", "RowHistoryTriggers")]
    [InlineData("", "Trigger", "ObjectMarker", "ObjectMarker")]
    public void A_trigger_entity_needs_the_triggers(string history, string? property, string none, string expected) =>
        Assert.Equal(
            expected.Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal),
            Needs(history, property, none.Split(' ')).Order(StringComparer.Ordinal));

    [Theory(DisplayName = "ORML-175 AC3 an Orm entity needs JsonDocument and RowLock and nothing of the triggers, and an Off entity needs nothing, whatever the manifest says")]
    [InlineData(Orm, null, "RowHistoryTriggers ObjectMarker", "")]
    [InlineData(Orm, null, "JsonDocument", "JsonDocument")]
    [InlineData(Orm, null, "RowLock", "RowLock")]
    [InlineData(Orm, null, "JsonDocument RowLock", "JsonDocument RowLock")]
    [InlineData("", "Orm", "JsonDocument RowLock", "JsonDocument RowLock")]
    [InlineData(Off, null, "RowHistoryTriggers ObjectMarker JsonDocument RowLock", "")]
    [InlineData("", "Off", "RowHistoryTriggers ObjectMarker JsonDocument RowLock", "")]
    [InlineData(TriggerMember, "Orm", "JsonDocument RowLock", "")]
    public void An_orm_entity_needs_the_document_and_the_lock(string history, string? property, string none, string expected) =>
        Assert.Equal(
            expected.Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal),
            Needs(history, property, none.Split(' ')).Order(StringComparer.Ordinal));

    [Fact(DisplayName = "ORML-175 AC3 a build of an Orm or Off entity succeeds on a manifest that says RowHistoryTriggers=None, apart from the refusal of the mode itself; a Trigger entity does not")]
    public void A_none_triggers_manifest_admits_orm_and_off_at_the_capability_layer()
    {
        var manifest = ("p", Manifest("RowHistoryTriggers", "ObjectMarker"));

        Assert.Equal(["ORMLITE066"], Run(Entity(Orm), null, "p", manifest).Ids);
        Assert.Equal(["ORMLITE066"], Run(Entity(Off), null, "p", manifest).Ids);
        Assert.Equal(["ORMLITE015", "ORMLITE015"], Run(Entity(), null, "p", manifest).Ids);
    }

    [Fact(DisplayName = "ORML-175 AC3 each provider is reported on its own, and the message names the entity, the mode, the capability and the provider")]
    public void The_message_names_entity_mode_capability_and_provider()
    {
        var run = Run(Entity(Orm), null, "p,q", ("p", Manifest("RowLock")), ("q", Manifest("RowLock", "JsonDocument")));
        var messages = run.Diagnostics.Where(d => d.Id == "ORMLITE015").Select(d => d.GetMessage()).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(3, messages.Length);
        Assert.All(messages, m =>
        {
            Assert.Contains("'Doc'", m, StringComparison.Ordinal);
            Assert.Contains("History = Orm", m, StringComparison.Ordinal);
        });
        Assert.Single(messages, m => m.Contains("provider 'p'", StringComparison.Ordinal) && m.Contains("RowLock", StringComparison.Ordinal));
        Assert.Single(messages, m => m.Contains("provider 'q'", StringComparison.Ordinal) && m.Contains("RowLock", StringComparison.Ordinal));
        Assert.Single(messages, m => m.Contains("provider 'q'", StringComparison.Ordinal) && m.Contains("JsonDocument", StringComparison.Ordinal));
        var trigger = Run(Entity(), null, "p", ("p", Manifest("RowHistoryTriggers"))).Diagnostics.Single(d => d.Id == "ORMLITE015").GetMessage();
        Assert.Contains("History = Trigger", trigger, StringComparison.Ordinal);
        Assert.Contains("RowHistoryTriggers", trigger, StringComparison.Ordinal);
        Assert.Contains("provider 'p'", trigger, StringComparison.Ordinal);
    }
}
