using Microsoft.CodeAnalysis;
using static Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers.ForeignKeyFixture;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// What the generator reads from a foreign key attribute that is not written in this compilation, or not written whole.
public sealed class ForeignKeyAttributeTests
{
    [Fact(DisplayName = "a declaration inherited from a referenced class is judged, with no place in this compilation")]
    public void A_referenced_declaration_has_no_location()
    {
        var library = Slice.Compilation(
            "using Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\nnamespace Library;\npublic class Base "
            + "{ [ForeignKey(\"fk_library\", ReferentialAction.Cascade)] public System.Guid Loose { get; set; } }",
            assembly: "Library");
        using var image = new MemoryStream();
        var emitted = library.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));

        var run = Slice.Generate(
            Slice.Usings + "[Table(\"derived\")] public class Derived : Library.Base { public System.Guid Id { get; set; } }",
            MetadataReference.CreateFromImage(image.ToArray()));

        Slice.Same([Invalid(Slice.Nowhere, "derived", "Loose", "UnknownRelation")], run.Diagnostics);
    }

    [Theory(DisplayName = "a null constraint name is an invalid name, on a reference and on a link")]
    [InlineData("ForeignKey(null!, ReferentialAction.Cascade)", "Parent Parent", "Parent", "children")]
    [InlineData("LinkForeignKey(LinkForeignKeyEnd.Source, null!, ReferentialAction.Cascade)",
        "System.Collections.Generic.List<Parent> Parents", "Parents", "children")]
    public void A_null_name_is_invalid(string attribute, string member, string navigation, string table)
    {
        var source = Slice.Usings + """
            [Table("parents")] public class Parent { public System.Guid Id { get; set; } }
            [Table("children")] public class Child
            {
                public System.Guid Id { get; set; }
                public System.Guid ParentId { get; set; }

            """ + (navigation == "Parents" ? "[ManyToMany(\"links\", \"child_id\", \"parent_id\")] " : "")
            + "[" + attribute + "] public " + member + " { get; set; } = null!; }";

        var run = Slice.Generate(source);

        Slice.Same([Invalid(Slice.At(source, "[", attribute), table, navigation, "InvalidName")], run.Diagnostics);
    }

    [Theory(DisplayName = "an attribute that does not bind its arguments is still refused as a declaration")]
    [InlineData("ForeignKey(\"fk_short\")", "Parent Parent", "Parent", "CS7036", "InvalidName")]
    [InlineData("LinkForeignKey(LinkForeignKeyEnd.Source)",
        "System.Collections.Generic.List<Parent> Parents", "Parents", "CS7036", "InvalidName")]
    [InlineData("ForeignKey(\"fk_broken\", Nothing)", "Parent Parent", "Parent", "CS0103", "InvalidDeleteAction")]
    public void A_broken_attribute_is_refused(
        string attribute, string member, string navigation, string error, string reason)
    {
        var source = Slice.Usings + """
            [Table("parents")] public class Parent { public System.Guid Id { get; set; } }
            [Table("children")] public class Child
            {
                public System.Guid Id { get; set; }
                public System.Guid ParentId { get; set; }

            """ + (navigation == "Parents" ? "[ManyToMany(\"links\", \"child_id\", \"parent_id\")] " : "")
            + "[" + attribute + "] public " + member + " { get; set; } = null!; }";

        var run = Slice.Generate(Slice.Compilation(source), inputErrors: [error]);

        Slice.Same([Invalid(Slice.At(source, "[", attribute), "children", navigation, reason)], run.Diagnostics);
    }
}
