// Provenance (§3.3): ORML-178; QA-authored probe (QaMessageProbe178, which killed the four surviving message
// mutants), adopted as a regular test; renamed and given this header and a summary, the assertions unchanged.
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.Navigation;

/// <summary>
/// ORML-178 AC-178-01: the way out the ORMLITE023 collection refusal names is pinned by its text: [Table] on the element, a
/// [JsonColumn] and [NotAColumn] for a plain element (and no family wording), [JsonColumn] and [NotAColumn] for a family member.
/// </summary>
public sealed class CollectionRefusalAdviceTests
{
    private static string Message(string element, string types)
    {
        var result = Generate.Run(
            "using System.Collections.Generic; " + types + " [Table(\"qp_owners\")] public class Owner { public Guid Id { get; set; }"
            + " [Reference(\"OwnerId\")] public List<" + element + "> Items { get; set; } = null!; }");
        return result.Single("ORMLITE023").GetMessage();
    }

    [Theory]
    [InlineData("Plain", "public class Plain { public Guid Id { get; set; } public Guid OwnerId { get; set; } }")]
    [InlineData("int", "")]
    public void A_plain_element_refusal_advises_table_jsoncolumn_and_notacolumn_and_not_a_family(string element, string types)
    {
        var message = Message(element, types);
        Assert.Contains("Put [Table] on the element type", message);
        Assert.Contains("[JsonColumn]", message);
        Assert.Contains("[NotAColumn]", message);
        Assert.DoesNotContain("single-table family", message);
    }

    [Fact]
    public void A_family_element_refusal_advises_jsoncolumn_and_notacolumn()
    {
        var message = Message("R",
            "[SingleTable(\"qp_family\", \"kind\")] public abstract class R { public Guid Id { get; set; } public Guid OwnerId { get; set; } }");
        Assert.Contains("[JsonColumn]", message);
        Assert.Contains("[NotAColumn]", message);
    }
}
