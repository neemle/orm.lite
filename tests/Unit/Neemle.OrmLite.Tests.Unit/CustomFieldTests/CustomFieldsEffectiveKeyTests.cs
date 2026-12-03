using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>§803 reviewer test (ORML-310, FULL, round 1): a CustomFields property that is the effective key (named Id, or an external Key = true) is ORMLITE058 (F310-3).</summary>
public sealed class CustomFieldsEffectiveKeyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_effective_key_cannot_be_a_custom_fields_bag(bool external)
    {
        var source = external
            ? """
              public sealed class Doc
              {
                  public CustomFields Fields { get; set; } = new();
                  public int Number { get; set; }
              }

              [ExternalMapping(typeof(Doc), "docs")]
              [ExternalColumn(nameof(Doc.Fields), "fields", Key = true)]
              [ExternalColumn(nameof(Doc.Number), "number")]
              public static partial class DocMap { }
              """
            : """
              [Table("docs")]
              public sealed class Doc
              {
                  public CustomFields Id { get; set; } = new();
                  public int Number { get; set; }
              }
              """;

        var result = Generate.Run(source);

        var refusal = Assert.Single(
            result.Diagnostics, d => d.Id == "ORMLITE058");

        Assert.Contains(
            external ? "Doc.Fields" : "Doc.Id",
            refusal.GetMessage());
        Assert.Empty(result.CompileErrors);
    }
}
