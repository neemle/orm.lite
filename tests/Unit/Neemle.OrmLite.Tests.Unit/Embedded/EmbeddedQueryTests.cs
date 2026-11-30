using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Embedded;

public sealed class EmbeddedQueryTests
{
    public sealed class Place
    {
        public string? City { get; set; }
    }

    public sealed class Shop
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = "";

        [Embedded("addr")] public Place? Address { get; set; }

        public Place? Plain { get; set; }
    }

    static EmbeddedQueryTests() => OrmMeta.Register<Shop>(EntityDescriptor.Of("Shop", "shops", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Name", "name", ColumnType.Text, false, false)
        .Property("Address.City", "addr_city", ColumnType.Text, true, false));

    private static Query<Shop> Shops() => new(ClosedDataSource.Context(), _ => new Shop());

    [Fact(DisplayName = "a filter on an embedded leaf reads its flattened column, the value bound as a parameter")]
    public void Filters_resolve_the_leaf_column()
    {
        var city = "Kyiv";

        var sql = Shops().Where(s => s.Address!.City == city && s.Name != "x").RenderSelect();

        Assert.Contains("\"addr_city\" = @p0", sql);
        Assert.Contains("\"name\" <> @p1", sql);
    }

    [Fact(DisplayName = "ordering, projecting and redacting an embedded leaf use the same flattened column")]
    public void Orders_projections_and_masks_resolve_the_leaf_column()
    {
        var ordered = Shops().OrderBy(s => s.Address!.City).RenderSelect();
        var masked = Shops().Redact(s => s.Address!.City).RenderProject([s => s.Address!.City]);

        Assert.Contains("ORDER BY \"addr_city\"", ordered);
        Assert.DoesNotContain("addr_city", masked);
    }

    [Fact(DisplayName = "a member of a property that is not [Embedded] stays a value, not a column")]
    public void Other_chains_are_not_columns()
    {
        var error = Assert.Throws<NotSupportedException>(() => Shops().Where(s => s.Plain!.City == "x").RenderSelect());

        Assert.StartsWith("Cannot compare s.Plain.City with \"x\"", error.Message);
    }
}
