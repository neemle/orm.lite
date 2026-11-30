using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

/// <summary>
/// ORML-123 with ORML-159: a [JsonColumn] on a variant's own member behaves as on any entity column. The variant reads
/// and writes it through the bound codec, and so does the root, which writes it off the variant instance.
/// </summary>
public sealed class VariantJsonColumnTests
{
    private const string Source = """
        public static class Codec
        {
            public static string Write<T>(T value) => "{}";
            public static T Read<T>(string json) => default!;
        }
        public sealed record Layout(string Theme, int Lanes);
        [SingleTable("boards", "kind")]
        public abstract class Board { [Key] public Guid Id { get; set; } public string Name { get; set; } = ""; }
        [Variant("kanban")]
        public sealed class Kanban : Board
        {
            [JsonColumn] public Layout Layout { get; set; } = new("light", 3);
            [JsonColumn] public System.Collections.Generic.List<string>? Tags { get; set; }
        }
        [Variant("list")]
        public sealed class Checklist : Board { public int Items { get; set; } }
        """;

    private static readonly BuildProperties Bound = BuildProperties.Of("OrmLiteJsonCodec", "Fixture.Codec");

    [Fact(DisplayName = "a variant's own [JsonColumn] builds and goes through the bound codec in the variant's Map and Values")]
    public void The_variant_reads_and_writes_through_the_codec()
    {
        var result = Generate.Run(Source, Bound);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = Tight(result.Text);
        Assert.Contains(Tight("e.Layout = global::Fixture.Codec.Read<global::Fixture.Layout>(r.GetString("), text);
        Assert.Contains(Tight("e.Tags = r.IsDBNull(o3) ? null : global::Fixture.Codec.Read<global::System.Collections.Generic.List<string>>("), text);
        Assert.Contains(Tight("global::Neemle.OrmLite.JsonColumns.Document<global::Fixture.Layout>(e.Layout, global::Fixture.Codec.Write<global::Fixture.Layout>)"), text);
    }

    [Fact(DisplayName = "the root writes a variant's own [JsonColumn] off the variant instance through the codec, and declares it a nullable JSON column")]
    public void The_root_writes_the_variant_column_through_the_codec()
    {
        var result = Generate.Run(Source, Bound);

        Assert.Empty(result.Diagnostics);
        var text = Tight(result.Text);
        Assert.Contains(Tight("global::Fixture.Kanban v => global::Neemle.OrmLite.JsonColumns.Document<global::Fixture.Layout>(v.Layout, global::Fixture.Codec.Write<global::Fixture.Layout>)"), text);
        Assert.Contains(Tight("global::Fixture.Kanban v => global::Neemle.OrmLite.JsonColumns.Document<global::System.Collections.Generic.List<string>>(v.Tags, global::Fixture.Codec.Write<global::System.Collections.Generic.List<string>>)"), text);
        Assert.Contains(Tight(".Property(\"Layout\", \"layout\", Nodes.ColumnType.Json, true, false)"), text);
        Assert.Contains(Tight(".JsonColumn(\"Layout\", global::Neemle.OrmLite.JsonColumns.Writer<global::Fixture.Layout>(global::Fixture.Codec.Write<global::Fixture.Layout>))"), text);
        Assert.DoesNotContain(Tight("v => v.Layout,"), text);
    }

    [Fact(DisplayName = "a variant's own [JsonColumn] without a bound codec is the same error as on any entity")]
    public void An_unbound_codec_is_reported_as_for_any_entity()
    {
        var result = Generate.Run(Source);

        var errors = result.Diagnostics.Where(d => d.Id == "ORMLITE044").Select(d => d.GetMessage()).ToList();
        Assert.Equal(2, errors.Count);
        Assert.Single(errors, m => m.StartsWith("'Kanban.Layout' is marked [JsonColumn]", StringComparison.Ordinal));
        Assert.Single(errors, m => m.StartsWith("'Kanban.Tags' is marked [JsonColumn]", StringComparison.Ordinal));
        Assert.All(result.Diagnostics, d => Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, d.Severity));
        Assert.Empty(result.CompileErrors);
    }

    private static string Tight(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", "");
}
