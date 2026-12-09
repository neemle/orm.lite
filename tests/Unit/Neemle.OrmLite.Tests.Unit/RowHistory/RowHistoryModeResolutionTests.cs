namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryModeResolutionTests
{
    private const string Off = ", History = RowHistoryMode.Off";

    private const string Orm = ", History = RowHistoryMode.Orm";

    private const string TriggerMember = ", History = RowHistoryMode.Trigger";

    private const string Undefined = ", History = (RowHistoryMode)7";

    private static HistoryGeneratorRun Run(string history, string? property) =>
        HistoryGeneratorRun.Run(HistoryGeneratorRun.Entity(history), property);

    [Theory(DisplayName = "ORML-175 AC1 the mode resolves attribute over build property over Trigger, and explicit means the attribute argument is written or the property is set to a name")]
    [InlineData("", null, "Trigger", false)]
    [InlineData("", "", "Trigger", false)]
    [InlineData("", "   ", "Trigger", false)]
    [InlineData(TriggerMember, null, "Trigger", true)]
    [InlineData("", "Trigger", "Trigger", true)]
    [InlineData("", " trigger ", "Trigger", true)]
    [InlineData("", "TRIGGER", "Trigger", true)]
    [InlineData(TriggerMember, "Off", "Trigger", true)]
    [InlineData(Off, null, "Off", true)]
    [InlineData(Off, "Trigger", "Off", true)]
    [InlineData(Orm, "Trigger", "Orm", true)]
    [InlineData("", "Off", "Off", true)]
    [InlineData("", "orm", "Orm", true)]
    [InlineData("", "bogus", "Trigger", false)]
    [InlineData("", "2", "Trigger", false)]
    [InlineData("", "Trigger;bogus", "Trigger", false)]
    [InlineData("", "Off,Orm", "Trigger", false)]
    public void The_resolution_order_holds(string history, string? property, string mode, bool explicitMode)
    {
        var resolved = Run(history, property).Resolved().Single();

        Assert.Equal((mode, explicitMode, (int?)null), resolved);
    }

    [Fact(DisplayName = "ORML-175 AC1 5 an attribute value that is no RowHistoryMode constant resolves to Trigger downstream and keeps the value that was written")]
    public void An_undefined_constant_resolves_to_trigger()
    {
        Assert.Equal(("Trigger", true, (int?)7), Run(Undefined, null).Resolved().Single());
        Assert.Equal(("Trigger", true, (int?)7), Run(Undefined, "Off").Resolved().Single());
    }

    [Theory(DisplayName = "ORML-175 AC1 5 the diagnostic ids and their counts of each cause: malformed property ORMLITE064, undefined constant ORMLITE065, resolved Off or Orm ORMLITE066")]
    [InlineData("", null, "")]
    [InlineData("", "", "")]
    [InlineData(TriggerMember, null, "")]
    [InlineData("", "Trigger", "")]
    [InlineData("", " trigger ", "")]
    [InlineData(TriggerMember, "Off", "")]
    [InlineData("", "Off", "ORMLITE066")]
    [InlineData("", "Orm", "ORMLITE066")]
    [InlineData(Off, null, "ORMLITE066")]
    [InlineData(Orm, null, "ORMLITE066")]
    [InlineData(Off, "Trigger", "ORMLITE066")]
    [InlineData("", "bogus", "ORMLITE064")]
    [InlineData("", "2", "ORMLITE064")]
    [InlineData("", "Trigger;bogus", "ORMLITE064")]
    [InlineData("", "Off,Orm", "ORMLITE064")]
    [InlineData(TriggerMember, "bogus", "ORMLITE064")]
    [InlineData(Off, "bogus", "ORMLITE064 ORMLITE066")]
    [InlineData(Undefined, null, "ORMLITE065")]
    [InlineData(Undefined, "Off", "ORMLITE065")]
    [InlineData(Undefined, "bogus", "ORMLITE064 ORMLITE065")]
    public void Each_cause_reports_its_own_id_once(string history, string? property, string expected) =>
        Assert.Equal(
            expected.Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal),
            Run(history, property).Ids.Order(StringComparer.Ordinal));

    [Fact(DisplayName = "ORML-175 AC1 an entity with no [SoftDelete] beside a soft one is left as it was, and only the soft one is resolved")]
    public void A_plain_entity_is_not_resolved()
    {
        const string plain = "[Table(\"plains\")] public class Plain { [Key] public Guid Id { get; set; } }\n";

        var run = HistoryGeneratorRun.Run(plain + HistoryGeneratorRun.Entity(Off), "Orm");

        Assert.Equal([("Off", true, (int?)null)], run.Resolved());
        Assert.Equal(["ORMLITE066"], run.Ids);
    }

    [Fact(DisplayName = "ORML-175 AC1 5 a resolved Off or Orm is refused once for each entity")]
    public void The_refusal_is_once_per_entity()
    {
        var two = HistoryGeneratorRun.Entity("", "Doc") + HistoryGeneratorRun.Entity("", "Note");
        var mixed = HistoryGeneratorRun.Entity(Off, "Doc") + HistoryGeneratorRun.Entity(TriggerMember, "Note")
            + HistoryGeneratorRun.Entity("", "Memo");

        Assert.Equal(["ORMLITE066", "ORMLITE066"], HistoryGeneratorRun.Run(two, "Off").Ids);
        Assert.Equal(["ORMLITE066", "ORMLITE066"], HistoryGeneratorRun.Run(mixed, "Orm").Ids);
        Assert.Equal(
            [("Off", true, (int?)null), ("Trigger", true, (int?)null), ("Orm", true, (int?)null)],
            HistoryGeneratorRun.Run(mixed, "Orm").Resolved());
    }

    [Fact(DisplayName = "ORML-175 AC1 the refusal of a mode names the entity and the mode, and the malformed property shows at most 64 characters, each outside letters, digits, '_', '.' and ',' as '?'")]
    public void The_messages_name_what_they_refuse()
    {
        var off = Run(Off, null).Diagnostics.Single(d => d.Id == "ORMLITE066").GetMessage();
        var undefined = Run(Undefined, null).Diagnostics.Single(d => d.Id == "ORMLITE065").GetMessage();
        var junk = string.Concat(Enumerable.Repeat("Trigger;", 12));
        var shown = Run("", junk).Diagnostics.Single(d => d.Id == "ORMLITE064").GetMessage();

        Assert.Contains("'Doc'", off, StringComparison.Ordinal);
        Assert.Contains("Off", off, StringComparison.Ordinal);
        Assert.Contains("'Doc'", undefined, StringComparison.Ordinal);
        Assert.Contains("History = 7", undefined, StringComparison.Ordinal);
        Assert.Equal(string.Concat(Enumerable.Repeat("Trigger?", 8)), shown.Split('\'')[1]);
    }

    [Fact(DisplayName = "ORML-175 AC1 a malformed property is Error severity, is reported once however many entities there are, and resolves every entity to Trigger")]
    public void A_malformed_property_is_one_error()
    {
        var two = HistoryGeneratorRun.Entity("", "Doc") + HistoryGeneratorRun.Entity(Off, "Note");
        var run = HistoryGeneratorRun.Run(two, "bogus");

        Assert.Equal(1, run.Count("ORMLITE064"));
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, run.Diagnostics.Single(d => d.Id == "ORMLITE064").Severity);
        Assert.Equal([("Trigger", false, (int?)null), ("Off", true, (int?)null)], run.Resolved());
    }

    [Theory(DisplayName = "ORML-175 AC6 the emission names the mode only when it is not Trigger, and the default and every explicit Trigger give the same text")]
    [InlineData("", null)]
    [InlineData(TriggerMember, null)]
    [InlineData("", "Trigger")]
    [InlineData("", " trigger ")]
    [InlineData(TriggerMember, "Off")]
    [InlineData("", "bogus")]
    [InlineData(Undefined, null)]
    public void A_trigger_entity_emits_exactly_what_it_emitted_before(string history, string? property)
    {
        var plain = Run("", null).Generated;
        var run = Run(history, property);

        Assert.Contains(".SoftDelete(", plain, StringComparison.Ordinal);
        Assert.Equal(plain, run.Generated);
        Assert.DoesNotContain("RowHistoryMode", run.Generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-175 AC6 an entity of mode Off or Orm is described with the mode, and its text differs from the Trigger text by that member alone")]
    [InlineData(Off, null, "Off")]
    [InlineData(Orm, null, "Orm")]
    [InlineData("", "Off", "Off")]
    [InlineData("", "Orm", "Orm")]
    public void An_off_or_orm_entity_emits_its_mode(string history, string? property, string mode)
    {
        var plain = Run("", null).Generated;
        var generated = Run(history, property).Generated;
        var member = ".History(RowHistoryMode." + mode + ")";

        Assert.Equal(1, generated.Split(member).Length - 1);
        Assert.Equal(plain, generated.Replace("\n        " + member, ""), ignoreLineEndingDifferences: true);
    }
}
