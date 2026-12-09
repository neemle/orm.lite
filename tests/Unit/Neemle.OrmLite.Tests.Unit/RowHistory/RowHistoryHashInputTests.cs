namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryHashInputTests
{
    private static RowHistoryTable Table(string name, RowHistoryMode mode) =>
        new(name, "id", "deleted_at", "", []) { Mode = mode };

    [Fact(DisplayName = "ORML-619 H1 a Trigger table named docs|orm and an Orm table named docs no longer share one identity: the set hash refuses the name")]
    public void A_name_that_imitates_the_orm_token_is_refused()
    {
        var failure = Assert.Throws<ArgumentException>(
            () => RowHistoryDdl.SetHash([Table("docs|orm", RowHistoryMode.Trigger)]));

        Assert.Equal("not an identifier: docs|orm (Parameter 't')", failure.Message);
        Assert.Equal("t", failure.ParamName);
    }

    [Theory(DisplayName = "ORML-619 H1 the set hash refuses a table name that is no identifier whatever the mode of the entry, and the other entries do not hide it")]
    [InlineData(RowHistoryMode.Trigger)]
    [InlineData(RowHistoryMode.Orm)]
    public void Every_tracked_entry_is_checked(RowHistoryMode mode)
    {
        var tables = new[] { Table("a_tab", RowHistoryMode.Trigger), Table("docs|orm", mode), Table("b_tab", RowHistoryMode.Orm) };

        Assert.Equal("t", Assert.Throws<ArgumentException>(() => RowHistoryDdl.SetHash(tables)).ParamName);
        Assert.Equal("t", Assert.Throws<ArgumentException>(() => RowHistoryDdl.SetHash("app.actor", tables)).ParamName);
    }

    [Fact(DisplayName = "ORML-619 H1 an entry of mode Off is not tracked, so its name is not read, and the valid hashes keep their literals")]
    public void An_off_entry_and_valid_names_are_unchanged()
    {
        Assert.Equal("b560db24114b320b", RowHistoryDdl.SetHash(
            [new("a_tab", "id", "deleted_at", "tenant_id", ["updated_at"]), Table("docs|orm", RowHistoryMode.Off)]));
    }
}
