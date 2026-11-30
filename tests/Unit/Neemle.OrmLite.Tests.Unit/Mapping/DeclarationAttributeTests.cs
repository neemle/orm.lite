using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Mapping;

// The mapping attributes are declarations the generator reads from source; at runtime they are plain attributes that a
// model carries and reflection can read back.
public sealed class DeclarationAttributeTests
{
    public sealed class Place
    {
        public string City { get; set; } = "";
    }

    [SingleTable("f", "kind")]
    public abstract class Root
    {
        [Embedded("at")] public Place At { get; set; } = new();
    }

    [Variant("a")]
    public sealed class Leaf : Root
    {
    }

    [ExternalMapping(typeof(Place), "places")]
    [ExternalColumn(nameof(Place.City), "city", Key = true)]
    [ExternalColumn(nameof(Place.City), "town")]
    public static class PlaceMap
    {
    }

    [Fact(DisplayName = "the mapping attributes are ordinary attributes a model carries at runtime")]
    public void The_declarations_are_plain_attributes()
    {
        Assert.Single(typeof(Root).GetProperty(nameof(Root.At))!.GetCustomAttributes(typeof(EmbeddedAttribute), false));
        Assert.Single(typeof(Root).GetCustomAttributes(typeof(SingleTableAttribute), false));
        Assert.Single(typeof(Leaf).GetCustomAttributes(typeof(VariantAttribute), false));
        Assert.Single(typeof(PlaceMap).GetCustomAttributes(typeof(ExternalMappingAttribute), false));
        var columns = typeof(PlaceMap).GetCustomAttributes(typeof(ExternalColumnAttribute), false).Cast<ExternalColumnAttribute>();
        Assert.Equal([true, false], columns.Select(c => c.Key).Order().Reverse());
    }
}
