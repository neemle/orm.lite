using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.JsonDocuments;

// ORML-429, FULL, round 2: the count of the others in ORMLITE062. Exactly one other column is named in the
// singular, and a JsonLiteValue column is not one of the others (EntityScan adds no site for it).
public sealed class JsonLiteNotLoadedCountTests
{
    [Fact(DisplayName = "exactly one other [JsonColumn] is named in the singular, and a JsonLiteValue is not counted")]
    public void One_other_property_is_singular_and_a_value_is_not_counted()
    {
        var result = Generate.Run("""
            public sealed record Prefs(string Theme);

            [Table("docs")]
            public sealed class Doc
            {
                [Key] public Guid Id { get; set; }
                [JsonColumn] public Neemle.JsonLite.JsonLiteValue Body { get; set; }
                [JsonColumn] public Prefs Prefs { get; set; } = new("light");
                [JsonColumn] public Prefs? Other { get; set; }
            }
            """, BuildProperties.Of("OrmLiteJsonLiteGenerator", "false"));

        Assert.Empty(result.CompileErrors);
        var warning = Assert.Single(result.Diagnostics, d => d.Id == "ORMLITE062");
        Assert.Contains("'Doc.Prefs' and 1 other [JsonColumn] property will not be read",
            warning.GetMessage(), StringComparison.Ordinal);
    }
}
