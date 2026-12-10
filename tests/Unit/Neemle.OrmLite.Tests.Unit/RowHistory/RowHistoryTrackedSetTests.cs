using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryTrackedSetTests
{
    private static EntityDescriptor Soft(string table) =>
        EntityDescriptor.Of("global::T." + table, table, true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", table);

    [Fact(DisplayName = "ORML-175 R4 the builder refuses a value that is not a RowHistoryMode constant and a mode before the soft deletion is declared")]
    public void The_builder_refuses_what_it_cannot_carry()
    {
        var plain = EntityDescriptor.Of("global::T.P", "p", true).Property("Id", "id", ColumnType.Uuid, false, true);

        Assert.Equal("mode", Assert.Throws<ArgumentOutOfRangeException>(() => Soft("a_tab").History((RowHistoryMode)7)).ParamName);
        Assert.Throws<InvalidOperationException>(() => plain.History(RowHistoryMode.Orm));
    }
}
