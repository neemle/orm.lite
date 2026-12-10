using Microsoft.CodeAnalysis;

namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryIncrementalTests
{
    private static readonly IncrementalStepRunReason[] Reused = [IncrementalStepRunReason.Cached, IncrementalStepRunReason.Unchanged];

    private static HistoryGeneratorRun Started(string? property) =>
        HistoryGeneratorRun.Start(HistoryGeneratorRun.Entity(), property, null);

    [Fact(DisplayName = "ORML-175 F8 a second run with nothing changed reuses the option step and the resolved step")]
    public void An_unchanged_run_reuses_both_steps()
    {
        var again = Started("Off").Run();

        Assert.All(again.Reasons(HistoryGeneratorRun.OptionStep), r => Assert.Contains(r, Reused));
        Assert.All(again.Reasons(HistoryGeneratorRun.ResolvedStep), r => Assert.Contains(r, Reused));
    }

    [Theory(DisplayName = "ORML-175 F8 spelling the same name another way (case, white space) leaves the option unchanged and does not run the resolution again")]
    [InlineData("Orm", " orm ")]
    [InlineData("Orm", "ORM")]
    [InlineData("Off", "\toff")]
    public void The_same_name_spelled_another_way_does_not_rerun_downstream(string first, string second)
    {
        var started = Started(first);
        var again = started.WithProperty(second);

        Assert.Equal([IncrementalStepRunReason.Unchanged], again.Reasons(HistoryGeneratorRun.OptionStep).ToArray());
        Assert.Equal([IncrementalStepRunReason.Cached], again.Reasons(HistoryGeneratorRun.ResolvedStep).ToArray());
        Assert.Equal(started.Generated, again.Generated);
    }

    [Fact(DisplayName = "ORML-175 F8 setting the property to Off where there was none changes the explicit flag and the option, and leaves the generated text as it was")]
    public void An_absent_property_becomes_an_explicit_off()
    {
        var absent = Started(null);
        var explicitOff = absent.WithProperty("Off");

        Assert.Equal([("Off", false, (int?)null)], absent.Resolved());
        Assert.Equal([("Off", true, (int?)null)], explicitOff.Resolved());
        Assert.Equal([IncrementalStepRunReason.Modified], explicitOff.Reasons(HistoryGeneratorRun.OptionStep).ToArray());
        Assert.Equal([IncrementalStepRunReason.Modified], explicitOff.Reasons(HistoryGeneratorRun.ResolvedStep).ToArray());
        Assert.Equal(absent.Generated, explicitOff.Generated);
    }

    [Fact(DisplayName = "ORML-175 F8 changing the property to another name changes the resolved model and the generated text")]
    public void Another_name_changes_the_model_and_the_text()
    {
        var off = Started("Off");
        var orm = off.WithProperty("Orm");

        Assert.Equal([IncrementalStepRunReason.Modified], orm.Reasons(HistoryGeneratorRun.OptionStep).ToArray());
        Assert.Equal([IncrementalStepRunReason.Modified], orm.Reasons(HistoryGeneratorRun.ResolvedStep).ToArray());
        Assert.Equal([("Orm", true, (int?)null)], orm.Resolved());
        Assert.NotEqual(off.Generated, orm.Generated);
        Assert.Contains(".History(RowHistoryMode.Orm)", orm.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-175 F8 removing the property again restores the model and the text of the run that never had it")]
    public void Removing_the_property_restores_the_first_model()
    {
        var absent = Started(null);
        var back = absent.WithProperty("Orm").WithProperty(null);

        Assert.Equal(absent.Resolved(), back.Resolved());
        Assert.Equal(absent.Generated, back.Generated);
    }
}
