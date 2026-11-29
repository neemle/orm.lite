namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>
/// ORML-119 (fresh pass round 1, R1-F4 and its sweep): an entity of a referenced assembly is not in this compilation's
/// model, so its key count is read from its symbol: a reference, a collection or a many-to-many to one with a composite
/// key is ORMLITE026 with no loader, exactly as for an entity of this compilation; one with a single key is untouched.
/// </summary>
public sealed class ExternalCompositeNavigationTests
{
    private static readonly Microsoft.CodeAnalysis.MetadataReference Library = Generate.Library("""
        [Table("ext_pairs")] public class Pair { [Key(Order = 1)] public Guid TenantId { get; set; } [Key(Order = 2)] public Guid Id { get; set; } public Guid OwnerId { get; set; } }
        [Table("ext_singles")] public class Single { [Key] public Guid Id { get; set; } public Guid OwnerId { get; set; } }
        """);

    private static string Owner(string navigation) =>
        "[Table(\"ext_owners\")] public class Owner { [Key] public Guid Id { get; set; } public Guid PairId { get; set; } "
        + "public Guid SingleId { get; set; } " + navigation + " }";

    [Theory(DisplayName = "AC-119-02 a navigation to an entity with a composite key in a referenced assembly is ORMLITE026 with no loader")]
    [InlineData("[Reference(nameof(PairId))] public Library.Pair? Pair { get; set; }", "LoadPairAsync")]
    [InlineData("[Reference(\"OwnerId\")] public System.Collections.Generic.List<Library.Pair> Pairs { get; set; } = new();", "LoadPairsAsync")]
    public void A_navigation_to_an_external_composite_is_refused(string navigation, string loader)
    {
        var result = Generate.Run(Owner(navigation), Library);

        Assert.Contains("has a composite key", result.Single("ORMLITE026").GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain(loader, result.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "AC-119-02 a navigation to an entity with a single key in a referenced assembly is untouched")]
    [InlineData("[Reference(nameof(SingleId))] public Library.Single? Single { get; set; }")]
    [InlineData("[Reference(\"OwnerId\")] public System.Collections.Generic.List<Library.Single> Singles { get; set; } = new();")]
    [InlineData("[ManyToMany(\"ext_owner_singles\", \"owner_id\", \"single_id\")] public System.Collections.Generic.List<Library.Single> Linked { get; set; } = new();")]
    public void A_navigation_to_an_external_single_key_is_untouched(string navigation)
    {
        var result = Generate.Run(Owner(navigation), Library);

        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "ORMLITE026");
    }
}
