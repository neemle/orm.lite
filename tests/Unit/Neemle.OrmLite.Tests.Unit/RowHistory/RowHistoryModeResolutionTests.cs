namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryModeResolutionTests
{
    private const string Off = ", History = RowHistoryMode.Off";

    private const string Orm = ", History = RowHistoryMode.Orm";

    private const string Undefined = ", History = (RowHistoryMode)7";

    private static HistoryGeneratorRun Run(string history, string? property) =>
        HistoryGeneratorRun.Run(HistoryGeneratorRun.Entity(history), property);

    [Theory(DisplayName = "ORML-175 AC1 the mode resolves attribute over build property over Off, and explicit means the attribute argument is written or the property is set to a name")]
    [InlineData("", null, "Off", false)]
    [InlineData("", "", "Off", false)]
    [InlineData("", "   ", "Off", false)]
    [InlineData(Off, null, "Off", true)]
    [InlineData(Off, "Orm", "Off", true)]
    [InlineData(Orm, "Off", "Orm", true)]
    [InlineData("", "Off", "Off", true)]
    [InlineData("", "orm", "Orm", true)]
    [InlineData("", "bogus", "Off", false)]
    [InlineData("", "2", "Off", false)]
    [InlineData("", "Trigger;bogus", "Off", false)]
    [InlineData("", "Off,Orm", "Off", false)]
    public void The_resolution_order_holds(string history, string? property, string mode, bool explicitMode)
    {
        var resolved = Run(history, property).Resolved().Single();

        Assert.Equal((mode, explicitMode, (int?)null), resolved);
    }

    [Fact(DisplayName = "ORML-175 AC1 5 an attribute value that is no RowHistoryMode constant resolves to Off downstream and keeps the value that was written")]
    public void An_undefined_constant_resolves_to_off()
    {
        Assert.Equal(("Off", true, (int?)7), Run(Undefined, null).Resolved().Single());
        Assert.Equal(("Off", true, (int?)7), Run(Undefined, "Off").Resolved().Single());
    }

    [Theory(DisplayName = "ORML-175 AC1 5 the diagnostic ids and their counts of each cause: malformed property ORMLITE064, undefined constant ORMLITE065, resolved Orm ORMLITE066, implicit Off ORMLITE067")]
    [InlineData("", null, "ORMLITE067")]
    [InlineData("", "", "ORMLITE067")]
    [InlineData("", "Off", "")]
    [InlineData("", "Orm", "ORMLITE066")]
    [InlineData(Off, null, "")]
    [InlineData(Orm, null, "ORMLITE066")]
    [InlineData(Off, "Orm", "")]
    [InlineData("", "bogus", "ORMLITE064 ORMLITE067")]
    [InlineData("", "2", "ORMLITE064 ORMLITE067")]
    [InlineData("", "Trigger;bogus", "ORMLITE064 ORMLITE067")]
    [InlineData("", "Off,Orm", "ORMLITE064 ORMLITE067")]
    [InlineData(Off, "bogus", "ORMLITE064")]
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

        var run = HistoryGeneratorRun.Run(plain + HistoryGeneratorRun.Entity(Orm), "Off");

        Assert.Equal([("Orm", true, (int?)null)], run.Resolved());
        Assert.Equal(["ORMLITE066"], run.Ids);
    }

    [Fact(DisplayName = "ORML-175 AC1 5 a resolved Orm is refused once for each entity")]
    public void The_refusal_is_once_per_entity()
    {
        var two = HistoryGeneratorRun.Entity("", "Doc") + HistoryGeneratorRun.Entity("", "Note");
        var mixed = HistoryGeneratorRun.Entity(Orm, "Doc") + HistoryGeneratorRun.Entity(Off, "Note")
            + HistoryGeneratorRun.Entity("", "Memo");

        Assert.Equal(["ORMLITE066", "ORMLITE066"], HistoryGeneratorRun.Run(two, "Orm").Ids);
        Assert.Equal(["ORMLITE066", "ORMLITE066"], HistoryGeneratorRun.Run(mixed, "Orm").Ids);
        Assert.Equal(
            [("Orm", true, (int?)null), ("Off", true, (int?)null), ("Orm", true, (int?)null)],
            HistoryGeneratorRun.Run(mixed, "Orm").Resolved());
    }

    [Fact(DisplayName = "ORML-175 AC1 the refusal of a mode names the entity and the mode, and the malformed property shows at most 64 characters, each outside letters, digits, '_', '.' and ',' as '?'")]
    public void The_messages_name_what_they_refuse()
    {
        var orm = Run(Orm, null).Diagnostics.Single(d => d.Id == "ORMLITE066").GetMessage();
        var undefined = Run(Undefined, null).Diagnostics.Single(d => d.Id == "ORMLITE065").GetMessage();
        var junk = string.Concat(Enumerable.Repeat("Trigger;", 12));
        var shown = Run("", junk).Diagnostics.Single(d => d.Id == "ORMLITE064").GetMessage();

        Assert.Contains("'Doc'", orm, StringComparison.Ordinal);
        Assert.Contains("Orm", orm, StringComparison.Ordinal);
        Assert.Contains("'Doc'", undefined, StringComparison.Ordinal);
        Assert.Contains("History = 7", undefined, StringComparison.Ordinal);
        Assert.Equal(string.Concat(Enumerable.Repeat("Trigger?", 8)), shown.Split('\'')[1]);
    }

    [Fact(DisplayName = "ORML-175 AC1 a malformed property is Error severity, is reported once however many entities there are, and resolves every entity to Off")]
    public void A_malformed_property_is_one_error()
    {
        var two = HistoryGeneratorRun.Entity("", "Doc") + HistoryGeneratorRun.Entity(Off, "Note");
        var run = HistoryGeneratorRun.Run(two, "bogus");

        Assert.Equal(1, run.Count("ORMLITE064"));
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, run.Diagnostics.Single(d => d.Id == "ORMLITE064").Severity);
        Assert.Equal([("Off", false, (int?)null), ("Off", true, (int?)null)], run.Resolved());
    }

    [Theory(DisplayName = "ORML-175 AC6 the emission names the mode only when it is not Off, and the default and every other way to resolve to Off give the same text")]
    [InlineData("", null)]
    [InlineData("", "bogus")]
    [InlineData(Undefined, null)]
    public void An_off_entity_emits_no_mode(string history, string? property)
    {
        var plain = Run("", null).Generated;
        var run = Run(history, property);

        Assert.Contains(".SoftDelete(", plain, StringComparison.Ordinal);
        Assert.Equal(plain, run.Generated);
        Assert.DoesNotContain("RowHistoryMode", run.Generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-175 AC6 an entity of mode Orm is described with the mode, and its text differs from the Off text by that member alone")]
    [InlineData(Orm, null, "Orm")]
    [InlineData("", "Orm", "Orm")]
    public void An_orm_entity_emits_its_mode(string history, string? property, string mode)
    {
        var plain = Run("", null).Generated;
        var generated = Run(history, property).Generated;
        var member = ".History(RowHistoryMode." + mode + ")";

        Assert.Equal(1, generated.Split(member).Length - 1);
        Assert.Equal(plain, generated.Replace("\n        " + member, ""), ignoreLineEndingDifferences: true);
    }
}
