using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

/// <summary>
/// ORML-123 with ORML-159: a [JsonColumn] on a variant's own member behaves as on any entity column. The variant reads
/// and writes it through the built-in codec, and so does the root, which writes it off the variant instance.
/// </summary>
public sealed class VariantJsonColumnTests
{
    private const string Source = """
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

    private const string Codec = "global::Neemle.JsonLite.JsonCodec";

    [Fact(DisplayName = "a variant's own [JsonColumn] builds and goes through the built-in codec in the variant's Map and Values")]
    public void The_variant_reads_and_writes_through_the_codec()
    {
        var result = Generate.Run(Source);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = Tight(result.Text);
        Assert.Contains(Tight("e.Layout = " + Codec + ".Read<global::Fixture.Layout>(r.GetString("), text);
        Assert.Contains(Tight("e.Tags = r.IsDBNull(o3) ? null : " + Codec + ".Read<global::System.Collections.Generic.List<string>>("), text);
        Assert.Contains(Tight("global::Neemle.OrmLite.JsonColumns.Document<global::Fixture.Layout>(e.Layout, " + Codec + ".Write<global::Fixture.Layout>)"), text);
    }

    [Fact(DisplayName = "the root writes a variant's own [JsonColumn] off the variant instance through the codec, and declares it a nullable JSON column")]
    public void The_root_writes_the_variant_column_through_the_codec()
    {
        var result = Generate.Run(Source);

        Assert.Empty(result.Diagnostics);
        var text = Tight(result.Text);
        Assert.Contains(Tight("global::Fixture.Kanban v => global::Neemle.OrmLite.JsonColumns.Document<global::Fixture.Layout>(v.Layout, " + Codec + ".Write<global::Fixture.Layout>)"), text);
        Assert.Contains(Tight("global::Fixture.Kanban v => global::Neemle.OrmLite.JsonColumns.Document<global::System.Collections.Generic.List<string>>(v.Tags, " + Codec + ".Write<global::System.Collections.Generic.List<string>>)"), text);
        Assert.Contains(Tight(".Property(\"Layout\", \"layout\", Nodes.ColumnType.Json, true, false)"), text);
        Assert.Contains(Tight(".JsonColumn(\"Layout\", global::Neemle.OrmLite.JsonColumns.Writer<global::Fixture.Layout>(" + Codec + ".Write<global::Fixture.Layout>))"), text);
        Assert.DoesNotContain(Tight("v => v.Layout,"), text);
    }

    [Fact(DisplayName = "a variant's own [JsonColumn] needs no binding: nothing is reported and nothing throws")]
    public void No_binding_is_reported()
    {
        var result = Generate.Run(Source);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.DoesNotContain("no usable JSON codec", result.Text);
    }

    private static string Tight(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", "");
}
