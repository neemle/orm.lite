namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistorySetHashTests
{
    private static readonly RowHistoryTable A = new("a_tab", "id", "deleted_at", "tenant_id", ["updated_at"]);

    private static readonly RowHistoryTable B = new("b_tab", "id", "deleted_at", "", []);

    private static readonly RowHistoryTable C = new("c_tab", "id", "deleted_at", "owner_id", ["x", "y"]);

    private static RowHistoryTable Mode(RowHistoryTable t, RowHistoryMode mode) => t with { Mode = mode };

    [Fact(DisplayName = "ORML-175 AC2 R4 the TRIGGER set hash of one table is the literal that origin/main 3fd2b901 computed")]
    public void One_trigger_table_keeps_its_hash() =>
        Assert.Equal("b560db24114b320b", RowHistoryDdl.SetHash([A]));

    [Theory(DisplayName = "ORML-175 AC2 the TRIGGER set hashes of both permutations of two tables and of three tables are the literals that origin/main 3fd2b901 computed")]
    [InlineData("228e5aa461cc3f52", "a_tab", "b_tab")]
    [InlineData("b734459958bab731", "b_tab", "a_tab")]
    [InlineData("ff3330c79ea2ffdf", "a_tab", "b_tab", "c_tab")]
    [InlineData("3c261b77e896c896", "c_tab", "b_tab", "a_tab")]
    public void Trigger_sets_keep_their_hashes(string expected, params string[] order)
    {
        var tables = order.Select(n => new[] { A, B, C }.Single(t => t.Table == n)).ToArray();

        Assert.Equal(expected, RowHistoryDdl.SetHash(tables));
    }

    [Fact(DisplayName = "ORML-175 AC2 a non-default actor setting and the empty set keep the hashes that origin/main 3fd2b901 computed")]
    public void Actor_setting_and_empty_set_keep_their_hashes()
    {
        Assert.Equal("9abe9e7e44fb0440", RowHistoryDdl.SetHash("app.actor", [A, B]));
        Assert.Equal("e3b0c44298fc1c14", RowHistoryDdl.SetHash([]));
        Assert.Equal("3e801f8802e1cc80", RowHistoryDdl.SetHash("app.actor", []));
        Assert.Equal("f9f559f7dd954d26", RowHistoryDdl.ArgumentsHash(A));
    }

    [Theory(DisplayName = "ORML-175 AC2 an ORM entry carries the token orm between the table and the arguments hash")]
    [InlineData("79e6ff6300a705c6", RowHistoryMode.Orm, RowHistoryMode.Off)]
    [InlineData("da7f844b85132952", RowHistoryMode.Trigger, RowHistoryMode.Orm)]
    [InlineData("829c494c4f31c74f", RowHistoryMode.Orm, RowHistoryMode.Trigger)]
    public void An_orm_entry_carries_its_token(string expected, RowHistoryMode first, RowHistoryMode second)
    {
        var tables = new[] { Mode(A, first), Mode(B, second) }.Where(t => t.Mode != RowHistoryMode.Off).ToArray();

        Assert.Equal(expected, RowHistoryDdl.SetHash([Mode(A, first), Mode(B, second)]));
        Assert.Equal(expected, RowHistoryDdl.SetHash(tables));
    }

    [Fact(DisplayName = "ORML-175 AC2 an OFF entity is absent from the set hash, and a set of OFF entities hashes as the empty set")]
    public void An_off_entity_is_absent()
    {
        Assert.Equal("b560db24114b320b", RowHistoryDdl.SetHash([A, Mode(B, RowHistoryMode.Off)]));
        Assert.Equal("b560db24114b320b", RowHistoryDdl.SetHash([Mode(B, RowHistoryMode.Off), A]));
        Assert.Equal("e3b0c44298fc1c14", RowHistoryDdl.SetHash([Mode(A, RowHistoryMode.Off), Mode(B, RowHistoryMode.Off)]));
        Assert.Equal("3e801f8802e1cc80", RowHistoryDdl.SetHash("app.actor", [Mode(A, RowHistoryMode.Off)]));
    }

    [Fact(DisplayName = "ORML-175 AC2 changing one entity's mode changes the hash and so the migration name, and an unchanged TRIGGER set does not")]
    public void A_mode_change_changes_the_hash()
    {
        var trigger = RowHistoryDdl.SetHash([A, B]);

        Assert.Equal(trigger, RowHistoryDdl.SetHash([Mode(A, RowHistoryMode.Trigger), Mode(B, RowHistoryMode.Trigger)]));
        Assert.NotEqual(trigger, RowHistoryDdl.SetHash([A, Mode(B, RowHistoryMode.Orm)]));
        Assert.NotEqual(trigger, RowHistoryDdl.SetHash([A, Mode(B, RowHistoryMode.Off)]));
        Assert.NotEqual(
            RowHistoryDdl.SetHash([A, Mode(B, RowHistoryMode.Orm)]), RowHistoryDdl.SetHash([A, Mode(B, RowHistoryMode.Off)]));
    }

    [Fact(DisplayName = "ORML-175 AC2 a mode that is not a RowHistoryMode constant is refused by name when the set is hashed")]
    public void An_undefined_mode_is_refused() =>
        Assert.Equal(
            "t",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => RowHistoryDdl.SetHash([new RowHistoryTable("t", "id", "deleted_at", "", []) { Mode = (RowHistoryMode)7 }]))
                .ParamName);
}
