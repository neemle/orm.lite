using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.Navigation;

/// <summary>
/// ORML-178: a collection navigation whose element the generator cannot load is refused at build time (ORMLITE023)
/// instead of becoming a to-one relation to a type named "List" whose loader calls ListOrm, which does not exist.
/// </summary>
public sealed class CollectionElementTests
{
    private const string Child = "[Table(\"kc_children\")] public class Child { public Guid Id { get; set; } public Guid OwnerId { get; set; } }";

    private const string Plain = "public class Plain { public Guid Id { get; set; } public Guid OwnerId { get; set; } }";

    private const string Vw = "[View(\"kc_view\")] public class Vw { [Key] public Guid Id { get; set; } public Guid OwnerId { get; set; } }";

    private static string Owner(string property) =>
        "using System.Collections.Generic; [Table(\"kc_owners\")] public class Owner { public Guid Id { get; set; } " + property + " }";

    private static void Refused(Generate.Result result, string reason)
    {
        var refusal = result.Single("ORMLITE023");
        Assert.Contains("'Owner.Items'", refusal.GetMessage());
        Assert.Contains(reason, refusal.GetMessage());
        Assert.DoesNotContain(result.Ids, id => id is "ORMLITE001" or "ORMLITE026");
        Assert.DoesNotContain("LoadItemsAsync", result.Text);
        Assert.Empty(result.CompileErrors);
    }

    [Theory(DisplayName = "AC-178-01 a keyed collection of a type that is not an entity is refused, and the output compiles")]
    [InlineData("List<Plain>", Plain, "its element type 'Plain' is not a [Table] entity")]
    [InlineData("IList<Plain>", Plain, "its element type 'Plain' is not a [Table] entity")]
    [InlineData("IReadOnlyList<Plain>", Plain, "its element type 'Plain' is not a [Table] entity")]
    [InlineData("List<int>", "", "its element type 'int' is not a [Table] entity")]
    [InlineData("List<int[]>", "", "its element type 'int[]' is not a [Table] entity")]
    public void A_keyed_collection_of_a_non_entity(string type, string types, string reason) =>
        Refused(Generate.Run(Owner("[Reference(\"OwnerId\")] public " + type + " Items { get; set; } = null!;") + types), reason);

    [Theory(DisplayName = "AC-178-01 a keyed collection of a view is refused with the view reason")]
    [InlineData("[Reference(\"OwnerId\")] ")]
    [InlineData("")]
    public void A_collection_of_a_view(string attribute) =>
        Refused(Generate.Run(Owner(attribute + "public List<Vw> Items { get; set; } = null!;") + Vw),
            "its element type 'Vw' is a view");

    [Theory(DisplayName = "AC-178-01 a keyed property of another generic collection shape is refused with the shape reason")]
    [InlineData("ICollection<Child>")]
    [InlineData("IEnumerable<Child>")]
    [InlineData("HashSet<Child>")]
    [InlineData("Dictionary<Guid, Child>")]
    public void A_keyed_property_of_another_shape(string type) =>
        Refused(Generate.Run(Owner("[Reference(\"OwnerId\")] public " + type + " Items { get; set; } = null!;") + Child),
            "is not a List<T>, IList<T> or IReadOnlyList<T>");

    [Theory(DisplayName = "AC-178-02 a keyed collection of a table entity is mapped and loads, in each list shape")]
    [InlineData("List<Child>")]
    [InlineData("IList<Child>")]
    [InlineData("IReadOnlyList<Child>")]
    public void A_keyed_collection_of_an_entity_is_mapped(string type)
    {
        var result = Generate.Run(Owner("[Reference(\"OwnerId\")] public " + type + " Items { get; set; } = null!;") + Child);

        Assert.Empty(result.Diagnostics);
        Assert.Contains("LoadItemsAsync", result.Text);
        Assert.Empty(result.CompileErrors);
    }

    [Fact(DisplayName = "AC-178-02 a collection of an entity of a referenced assembly stays mapped, and the output compiles")]
    public void A_collection_of_a_referenced_entity_is_mapped()
    {
        var library = GeneratedLibrary.Of("[Table(\"lib_items\")] public class LibItem { public Guid Id { get; set; } public Guid OwnerId { get; set; } }");

        var result = Generate.Run(Owner("[Reference(\"OwnerId\")] public List<Library.LibItem> Items { get; set; } = null!;"), library);

        Assert.Empty(result.Diagnostics);
        Assert.Contains("LoadItemsAsync", result.Text);
        Assert.Empty(result.CompileErrors);
    }

    private const string Family = "[SingleTable(\"kc_family\", \"kind\")] public abstract class R { public Guid Id { get; set; } public Guid OwnerId { get; set; } } [Variant(\"a\")] public sealed class A : R { }";

    [Theory(DisplayName = "AC-178-01 a keyed collection of a single-table family root or variant is refused as a non-entity, and the output compiles")]
    [InlineData("R")]
    [InlineData("A")]
    public void A_keyed_collection_of_a_family_member_is_refused(string element) =>
        Refused(Generate.Run(Owner("[Reference(\"OwnerId\")] public List<" + element + "> Items { get; set; } = null!;") + Family),
            "its element type '" + element + "' is not a [Table] entity");

    [Fact(DisplayName = "AC-178-03 a keyless collection of a single-table family root stays ORMLITE001")]
    public void A_keyless_collection_of_a_family_root_is_unmapped() =>
        AssertUnmapped(Generate.Run(Owner("public List<R> Items { get; set; } = null!;") + Family));

    [Fact(DisplayName = "AC-178-05 a keyed string is not mistaken for a collection")]
    public void A_keyed_string_is_not_a_collection() =>
        Assert.DoesNotContain("ORMLITE023", Generate.Run(Owner("[Reference(\"OwnerId\")] public string Items { get; set; } = \"\";")).Ids);

    [Fact(DisplayName = "AC-178-05 a keyed array is left to the column mapping")]
    public void A_keyed_array_is_left_to_the_column_mapping() =>
        AssertUnmapped(Generate.Run(Owner("[Reference(\"OwnerId\")] public Plain[] Items { get; set; } = null!;") + Plain));

    [Fact(DisplayName = "AC-178-05 a keyed reference to an entity that is itself enumerable stays a relation")]
    public void A_keyed_reference_to_an_enumerable_entity_is_a_relation()
    {
        var result = Generate.Run(
            "using System.Collections.Generic; [Table(\"kc_bags\")] public class Bag : List<int> { public Guid Id { get; set; } }"
            + " [Table(\"kc_bag_notes\")] public class BagNote { public Guid Id { get; set; } public Guid BagKey { get; set; } [Reference(\"BagKey\")] public Bag? Bag { get; set; } }");

        Assert.DoesNotContain("ORMLITE023", result.Ids);
    }

    [Fact(DisplayName = "AC-178-03 a keyless collection of a plain class keeps ORMLITE001")]
    public void A_keyless_collection_of_a_plain_class() =>
        AssertUnmapped(Generate.Run(Owner("public List<Plain> Items { get; set; } = null!;") + Plain));

    [Fact(DisplayName = "AC-178-03 a keyless list of text keeps ORMLITE001")]
    public void A_keyless_list_of_text() =>
        AssertUnmapped(Generate.Run(Owner("public List<string> Items { get; set; } = null!;")));

    [Fact(DisplayName = "AC-178-03 a keyless property of another generic shape keeps ORMLITE001")]
    public void A_keyless_property_of_another_shape() =>
        AssertUnmapped(Generate.Run(Owner("public ICollection<Child> Items { get; set; } = null!;") + Child));

    private static void AssertUnmapped(Generate.Result result)
    {
        Assert.Equal("ORMLITE001", Assert.Single(result.Ids));
        Assert.Empty(result.CompileErrors);
    }

    [Fact(DisplayName = "AC-178-05 a keyed to-one reference to an entity is still a relation")]
    public void A_keyed_reference_to_an_entity_is_a_relation()
    {
        var result = Generate.Run(
            "[Table(\"kc_notes\")] public class Note { public Guid Id { get; set; } public Guid TargetKey { get; set; } [Reference(\"TargetKey\")] public Child? Target { get; set; } }" + Child);

        Assert.Empty(result.Diagnostics);
        Assert.Contains("LoadTargetAsync", result.Text);
    }

    [Fact(DisplayName = "AC-178-05 a keyed nullable value that is not a collection is not refused as one")]
    public void A_keyed_property_that_is_not_enumerable_is_left_alone()
    {
        var result = Generate.Run("[Table(\"kc_nv\")] public class Nv { public Guid Id { get; set; } [Reference(\"Id\")] public Guid? Other { get; set; } }");

        Assert.DoesNotContain("ORMLITE023", result.Ids);
    }
}
