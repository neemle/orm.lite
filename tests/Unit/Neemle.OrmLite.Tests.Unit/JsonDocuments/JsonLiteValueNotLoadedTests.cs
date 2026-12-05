using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.JsonDocuments;

// ORML-429, FULL, round 1: ORMLITE062 says that a [JsonColumn] property "will not be read or written" when no
// JsonLite generator is loaded. Neemle.JsonLite.JsonLiteValue has its codec in the runtime assembly
// (JsonCodec.Read<JsonLiteValue> works with no generator), so a project whose only [JsonColumn] properties are
// JsonLiteValue works as it stands.
public sealed class JsonLiteValueNotLoadedTests
{
    private const string OnlyValues = """
        [Table("docs")]
        public sealed class Doc
        {
            [Key] public Guid Id { get; set; }
            [JsonColumn] public Neemle.JsonLite.JsonLiteValue Body { get; set; }
            [JsonColumn] public Neemle.JsonLite.JsonLiteValue? Extra { get; set; }
        }
        """;

    [Fact(DisplayName = "a [JsonColumn] of JsonLiteValue needs no generated codec, so false reports nothing")]
    public void A_json_lite_value_column_is_not_a_site()
    {
        var result = Generate.Run(OnlyValues, BuildProperties.Of("OrmLiteJsonLiteGenerator", "false"));

        Assert.Empty(result.CompileErrors);
        Assert.DoesNotContain("ORMLITE062", result.Ids);
    }
}
