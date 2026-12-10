namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryModeValueTests
{
    [Fact(DisplayName = "ORML-175 AC1 RowHistoryMode has the two constants Off 0 and Orm 1, in that order")]
    public void The_enum_has_two_constants()
    {
        Assert.Equal(["Off", "Orm"], Enum.GetNames<RowHistoryMode>());
        Assert.Equal([0, 1], Enum.GetValues<RowHistoryMode>().Select(m => (int)m));
    }

    [Fact(DisplayName = "ORML-175 AC1 the generator's own mode enum carries the same names and values as RowHistoryMode")]
    public void The_generator_enum_mirrors_the_runtime_enum()
    {
        var mirror = typeof(Generator.OrmGenerator).Assembly.GetType("Neemle.OrmLite.Generator.HistoryMode")!;

        Assert.Equal(Enum.GetNames<RowHistoryMode>(), Enum.GetNames(mirror));
        Assert.Equal(
            Enum.GetValues<RowHistoryMode>().Select(m => (int)m),
            Enum.GetValues(mirror).Cast<object>().Select(m => (int)m));
    }

    [Fact(DisplayName = "ORML-175 AC1 [SoftDelete] without History reads Off, and History is an init member that takes each constant")]
    public void The_attribute_member_defaults_to_off()
    {
        Assert.Equal(RowHistoryMode.Off, new SoftDeleteAttribute().History);
        Assert.Equal(RowHistoryMode.Off, new SoftDeleteAttribute { History = RowHistoryMode.Off }.History);
        Assert.Equal(RowHistoryMode.Orm, new SoftDeleteAttribute("Gone") { History = RowHistoryMode.Orm }.History);
        Assert.Contains(
            "IsExternalInit",
            typeof(SoftDeleteAttribute).GetProperty(nameof(SoftDeleteAttribute.History))!.SetMethod!
                .ReturnParameter.GetRequiredCustomModifiers().Select(m => m.Name));
    }
}
