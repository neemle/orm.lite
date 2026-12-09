namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryModeValueTests
{
    [Fact(DisplayName = "ORML-175 AC1 RowHistoryMode has the three constants Off 0, Orm 1 and Trigger 2, in that order")]
    public void The_enum_has_three_constants()
    {
        Assert.Equal(["Off", "Orm", "Trigger"], Enum.GetNames<RowHistoryMode>());
        Assert.Equal([0, 1, 2], Enum.GetValues<RowHistoryMode>().Select(m => (int)m));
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

    [Fact(DisplayName = "ORML-175 AC1 [SoftDelete] without History reads Trigger, and History is an init member that takes each constant")]
    public void The_attribute_member_defaults_to_trigger()
    {
        Assert.Equal(RowHistoryMode.Trigger, new SoftDeleteAttribute().History);
        Assert.Equal(RowHistoryMode.Off, new SoftDeleteAttribute { History = RowHistoryMode.Off }.History);
        Assert.Equal(RowHistoryMode.Orm, new SoftDeleteAttribute("Gone") { History = RowHistoryMode.Orm }.History);
        Assert.Contains(
            "IsExternalInit",
            typeof(SoftDeleteAttribute).GetProperty(nameof(SoftDeleteAttribute.History))!.SetMethod!
                .ReturnParameter.GetRequiredCustomModifiers().Select(m => m.Name));
    }

    [Fact(DisplayName = "ORML-175 R4 a hand-built SoftDeletion and RowHistoryTable keep the Trigger mode, and the records keep their positional shape")]
    public void Hand_built_records_default_to_trigger()
    {
        var table = new RowHistoryTable("t", "id", "deleted_at", "", []);
        var (name, key, soft, tenant, unversioned) = table;

        Assert.Equal(RowHistoryMode.Trigger, table.Mode);
        Assert.Equal(("t", "id", "deleted_at", ""), (name, key, soft, tenant));
        Assert.Empty(unversioned);
        Assert.Equal(5, typeof(RowHistoryTable).GetConstructors().Single().GetParameters().Length);
        Assert.Equal(10, typeof(SoftDeletion).GetConstructors().Single().GetParameters().Length);
        Assert.Equal(
            RowHistoryMode.Trigger,
            EntityDescriptor.Of("Doc", "docs", true).SoftDelete("DeletedAt", "deleted_at", "doc").Soft!.Mode);
    }
}
