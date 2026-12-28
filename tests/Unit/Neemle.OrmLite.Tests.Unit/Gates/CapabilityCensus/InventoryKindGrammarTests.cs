using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class InventoryKindGrammarTests
{
    [Fact(DisplayName = "X1: the exception key belongs to exception rows alone and spells their id")]
    public void The_exception_key_follows_the_kind()
    {
        Refused("X1", SampleInventory.Feature, SampleInventory.Exception, "packaging");
        Refused("X1", SampleInventory.ExceptionRow, SampleInventory.Exception, "-");
        Refused("X1", SampleInventory.ExceptionRow, SampleInventory.Exception, "nativeaot");
    }

    [Fact(DisplayName = "X2: an exception row has no chapter")]
    public void An_exception_row_has_no_chapter() =>
        Refused("X2", SampleInventory.ExceptionRow, SampleInventory.Chapters, "1");

    [Theory(DisplayName = "X3: the evidence of a provider row is the level of SQLite and then of PostgreSQL")]
    [InlineData("-")]
    [InlineData("sqlite=Native")]
    [InlineData("sqlite=Native postgres=Full")]
    [InlineData("postgres=Native sqlite=Native")]
    [InlineData("sqlite=Native  postgres=Native")]
    public void Bad_levels_are_refused(string evidence) =>
        Refused("X3", SampleInventory.Provider, SampleInventory.Evidence, evidence);

    [Fact(DisplayName = "X4: a feature row has no evidence, and no surface exactly when it is one of three")]
    public void A_feature_row_owes_a_surface_unless_listed()
    {
        Refused("X4", SampleInventory.Feature, SampleInventory.Evidence, "tests/A");
        Refused("X4", SampleInventory.Feature, SampleInventory.Surface, "-");
        Refused("X4", SampleInventory.Feature, SampleInventory.Id, "feature.pool-options");
    }

    [Theory(DisplayName = "X4: the three surface-less features are admitted without a surface")]
    [InlineData("feature.pool-options")]
    [InlineData("feature.connection-urls")]
    [InlineData("feature.replica-reads")]
    public void A_listed_feature_needs_no_surface(string id)
    {
        var row = SampleInventory.With(SampleInventory.Feature, SampleInventory.Surface, "-");
        Assert.Single(CapabilityInventory.Parse(
            SampleInventory.Text(SampleInventory.With(row, SampleInventory.Id, id))));
    }

    [Theory(DisplayName = "X5: exception evidence is distinct paths under tests or scripts, not the old test tier")]
    [InlineData("-")]
    [InlineData("tests")]
    [InlineData("src/A")]
    [InlineData("/tests/A")]
    [InlineData("tests/A/")]
    [InlineData("tests/../src")]
    [InlineData("tests/Tests")]
    [InlineData("tests/Tests/A.cs")]
    [InlineData("tests/./Tests")]
    [InlineData("tests/A tests/A")]
    [InlineData("tests/A  tests/B")]
    public void Bad_evidence_paths_are_refused(string evidence) =>
        Refused("X5", SampleInventory.ExceptionRow, SampleInventory.Evidence, evidence);

    [Fact(DisplayName = "X5: a folder whose name only starts like the old test tier is admitted")]
    public void A_neighbour_of_the_old_tier_is_admitted() => Assert.Single(CapabilityInventory.Parse(
        SampleInventory.Text(SampleInventory.With(
            SampleInventory.ExceptionRow, SampleInventory.Evidence, "tests/TestsX"))));

    private static void Refused(string rule, string row, int column, string value) =>
        SampleInventory.Refused(rule, SampleInventory.Text(SampleInventory.With(row, column, value)));
}
