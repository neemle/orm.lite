using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.Navigation;

/// <summary>
/// ORML-178 controls beside the reviewer test of round 2 of the new pass: a [Table] entity that is itself enumerable
/// stays a to-one target (with and without a nullable annotation), and the refusal of a keyed list of a single-table
/// family member does not tell the author to put [Table] on a type that must not carry it.
/// </summary>
public sealed class EnumerableEntityReferenceControlTests
{
    [Theory(DisplayName = "AC-178-05 a keyed to-one reference to an enumerable [Table] entity keeps its loader")]
    [InlineData("Bag")]
    [InlineData("Bag?")]
    public void An_enumerable_table_entity_remains_a_to_one_target(string targetType)
    {
        var result = Generate.Run(
            "using System.Collections.Generic; [Table(\"kc_bags\")] public class Bag : List<int> { public Guid Id { get; set; } }"
            + " [Table(\"kc_bag_notes\")] public class BagNote { public Guid Id { get; set; } public Guid BagKey { get; set; }"
            + " [Reference(nameof(BagKey))] public " + targetType + " Bag { get; set; } }");

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains("LoadBagAsync", result.Text);
    }

    [Theory(DisplayName = "AC-178-01 the refusal of a keyed list of a family member offers no [Table] on the element")]
    [InlineData("R")]
    [InlineData("A")]
    public void The_refusal_for_a_family_element_does_not_advise_table(string element)
    {
        var result = Generate.Run(
            "using System.Collections.Generic; [Table(\"kc_owners\")] public class Owner { public Guid Id { get; set; }"
            + " [Reference(\"OwnerId\")] public List<" + element + "> Items { get; set; } = null!; }"
            + " [SingleTable(\"kc_family\", \"kind\")] public abstract class R { public Guid Id { get; set; } public Guid OwnerId { get; set; } }"
            + " [Variant(\"a\")] public sealed class A : R { }");

        var message = result.Single("ORMLITE023").GetMessage();
        Assert.Contains("its element type '" + element + "' is not a [Table] entity", message);
        Assert.Contains("single-table family", message);
        Assert.DoesNotContain("Put [Table]", message);
        Assert.Empty(result.CompileErrors);
    }
}
