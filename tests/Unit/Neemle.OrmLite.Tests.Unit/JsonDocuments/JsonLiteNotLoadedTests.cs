using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.JsonDocuments;

/// <summary>
/// ORML-395 AC3: the generator reports ORMLITE062 (a Warning) when the package's build target said that no
/// Neemle.JsonLite analyzer is loaded (build property OrmLiteJsonLiteGenerator exactly "false") and a [JsonColumn]
/// property became a column; once per compilation, at the first such property. Every other value, or none (an
/// in-process compile has no package targets), and a compilation without a [JsonColumn] property stay silent.
/// </summary>
public sealed class JsonLiteNotLoadedTests
{
    private const string Id = "ORMLITE062";

    private const string Two = """
        public sealed record Prefs(string Theme, int Size);
        public sealed record Pin(int X, int Y);
        [Table("settings")]
        public sealed class Setting
        {
            [Key] public Guid Id { get; set; }
            public string Name { get; set; } = "";
            [JsonColumn] public Prefs Prefs { get; set; } = new("light", 1);
            [JsonColumn] public Pin? Anchor { get; set; }
        }
        [Table("boards")]
        public sealed class Board
        {
            [Key] public Guid Id { get; set; }
            [JsonColumn] public Pin? Corner { get; set; }
        }
        """;

    private const string None = """
        [Table("plain")]
        public sealed class Plain
        {
            [Key] public Guid Id { get; set; }
            public string Name { get; set; } = "";
        }
        """;

    private static BuildProperties Generator(string value) => BuildProperties.Of("OrmLiteJsonLiteGenerator", value);

    [Fact(DisplayName = "AC3 false with a [JsonColumn] is one warning at the first property, naming it and the others")]
    public void False_with_a_json_column_warns_once()
    {
        var result = Generate.Run(Two, Generator("false"));

        var warning = Assert.Single(result.Diagnostics, d => d.Id == Id);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal("Prefs", warning.Location.SourceTree!.GetText().ToString(warning.Location.SourceSpan));
        var message = warning.GetMessage();
        Assert.Contains("'Setting.Prefs' and 2 other [JsonColumn] properties", message, StringComparison.Ordinal);
        Assert.Contains("Neemle.JsonLite's generator is not loaded", message, StringComparison.Ordinal);
        Assert.Contains("register the codecs by hand", message, StringComparison.Ordinal);
        Assert.Empty(result.CompileErrors);
    }

    [Fact(DisplayName = "AC3 one [JsonColumn] property is named alone, with no count of others")]
    public void One_property_has_no_count()
    {
        var result = Generate.Run("""
            public sealed record Pin(int X, int Y);
            [Table("boards")]
            public sealed class Board
            {
                [Key] public Guid Id { get; set; }
                [JsonColumn] public Pin? Corner { get; set; }
            }
            """, Generator("false"));

        var message = Assert.Single(result.Diagnostics, d => d.Id == Id).GetMessage();
        Assert.StartsWith("[JsonColumn] property 'Board.Corner' will not be read", message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "AC3 a value other than exactly false, and no value, reports nothing")]
    [InlineData("true")]
    [InlineData("False")]
    [InlineData("FALSE")]
    [InlineData(" false")]
    [InlineData("")]
    [InlineData("0")]
    public void Any_other_value_is_silent(string value)
    {
        var result = Generate.Run(Two, Generator(value));

        Assert.DoesNotContain(Id, result.Ids);
    }

    [Fact(DisplayName = "AC2 AC3 a compilation with no build property (an in-process compile) reports nothing")]
    public void An_absent_property_is_silent()
    {
        var result = Generate.Run(Two);

        Assert.Empty(result.Diagnostics);
    }

    [Fact(DisplayName = "AC2 AC3 false with no [JsonColumn] property reports nothing")]
    public void No_json_column_is_silent()
    {
        var result = Generate.Run(None, Generator("false"));

        Assert.Empty(result.Diagnostics);
    }

    [Fact(DisplayName = "AC3 a [JsonColumn] the generator refuses (a scalar) is not counted: ORMLITE056 alone")]
    public void A_refused_json_column_is_not_a_site()
    {
        var result = Generate.Run("""
            [Table("boards")]
            public sealed class Board
            {
                [Key] public Guid Id { get; set; }
                [JsonColumn] public string Theme { get; set; } = "";
            }
            """, Generator("false"));

        Assert.Equal(["ORMLITE056"], result.Ids);
    }

    [Fact(DisplayName = "AC4 a leftover OrmLiteJsonCodec property stays silent, with or without the other property")]
    public void A_leftover_codec_property_is_silent()
    {
        var leftover = BuildProperties.Of(("OrmLiteJsonCodec", "Nowhere.Codec"), ("OrmLiteJsonLiteGenerator", "true"));

        Assert.Empty(Generate.Run(Two, leftover).Diagnostics);
        Assert.Empty(Generate.Run(Two, BuildProperties.Of("OrmLiteJsonCodec", "Nowhere.Codec")).Diagnostics);
    }
}
