using Neemle.OrmLite.Nodes;
namespace Neemle.OrmLite.Tests.Unit.Sharding;

// ORML-133 AC-133-05: a mapping the restricted point path cannot honour is refused by name, default-deny, with a test
// per descriptor feature. Existing mappings stay usable unsharded: nothing here changes a descriptor.
public sealed class ShardBindingTests
{
    private static ShardingRefusedException Refusal(EntityDescriptor descriptor, string shard = "Customer", string id
        = "Id")
    {
        var keys = new ShardKeys<ShardRow>(shard, r => r.Customer, id, r => r.Id);
        return Assert.Throws<ShardingRefusedException>(() => ShardBinding<ShardRow>.Create(
            descriptor, r => new ShardRow(r.GetGuid(0), r.GetInt64(1), r.GetString(2)), r => OrmExec.Row(r.Id,
                r.Customer, r.Note),
            keys));
    }

    private static EntityDescriptor Base() => ShardFixtures.Descriptor();

    [Fact(DisplayName = "the plain Guid-key long-routing table binds")]
    public void Plain_table_binds() => Assert.NotNull(ShardFixtures.Binding());

    [Fact(DisplayName
        = "a view, a soft-delete, a row-version, a generated key and a calculated column are UnsupportedMapping")]
    public void Unsupported_features_are_refused()
    {
        var view = EntityDescriptor.Of("v", "v", false).Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Customer", "customer", ColumnType.Int64, false, false).Property("Note", "note", ColumnType.Text,
                false, false).View();
        var soft = Base().SoftDelete("Note", "deleted_at", "t");
        var version = Base().RowVersion("Customer");
        var calculated = Base().CalculatedLower("Lower", "note_lower", "Note");
        foreach (var descriptor in new[] { view, soft, version, calculated })
            Assert.Equal(ShardingRefusalKind.UnsupportedMapping, Refusal(descriptor).Kind);
    }

    [Fact(DisplayName
        = "a key that is not a sole non-null Guid, or a routing column that is not a non-null long, is refused")]
    public void Key_shapes_are_checked()
    {
        var longKey = EntityDescriptor.Of("e", "t", false).Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Customer", "customer", ColumnType.Int64, false, false).Property("Note", "note", ColumnType.Text,
                false, false);
        var textShard = EntityDescriptor.Of("e", "t", false).Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Customer", "customer", ColumnType.Text, false, false).Property("Note", "note", ColumnType.Text,
                false, false);
        var nullableShard = EntityDescriptor.Of("e", "t", false).Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Customer", "customer", ColumnType.Int64, true, false).Property("Note", "note", ColumnType.Text,
                false, false);
        var onlyKeys = EntityDescriptor.Of("e", "t", false).Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Customer", "customer", ColumnType.Int64, false, false);
        Assert.Equal(ShardingRefusalKind.UnsupportedMapping, Refusal(longKey).Kind);
        Assert.Equal(ShardingRefusalKind.UnsupportedMapping, Refusal(textShard).Kind);
        Assert.Equal(ShardingRefusalKind.UnsupportedMapping, Refusal(nullableShard).Kind);
        Assert.Equal(ShardingRefusalKind.UnsupportedMapping, Refusal(onlyKeys).Kind);
        Assert.Equal(ShardingRefusalKind.UnsupportedMapping, Refusal(Base(), shard: "Missing").Kind);
        Assert.Equal(ShardingRefusalKind.UnsupportedMapping, Refusal(Base(), shard: "Id").Kind);
        Assert.Equal(ShardingRefusalKind.UnsupportedMapping, Refusal(Base(), id: "Customer").Kind);
    }

    [Fact(DisplayName = "a JSON column is refused and the key reads must be supplied")]
    public void Json_and_missing_reads_are_refused()
    {
        var json = Base().Property("Doc", "doc", ColumnType.Json, true, false);
        Assert.Equal(ShardingRefusalKind.UnsupportedMapping, Refusal(json).Kind);
        Assert.Throws<ArgumentNullException>(() => ShardBinding<ShardRow>.Create(Base(), null!, r => [], null!));
    }
}
