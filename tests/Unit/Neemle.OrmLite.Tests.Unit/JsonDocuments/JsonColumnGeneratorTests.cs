using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.JsonDocuments;

/// <summary>ORML-159 AC1/AC2: the generated code of a [JsonColumn] property calls the bound codec, and only it.</summary>
public sealed class JsonColumnGeneratorTests
{
    private const string Codec = """
        public static class Codec
        {
            public static string Write<T>(T value) => "{}";
            public static T Read<T>(string json) => default!;
        }
        """;

    private const string Entity = """
        public sealed record Prefs(string Theme, int Size);
        public struct Point { public int X { get; set; } }
        [Table("settings")]
        public sealed class Setting
        {
            [Key] public Guid Id { get; set; }
            [JsonColumn] public Prefs Prefs { get; set; } = new("light", 1);
            [JsonColumn] public System.Collections.Generic.List<string>? Labels { get; set; }
            [JsonColumn] public Point? Pin { get; set; }
            [JsonColumn] public Point Anchor { get; set; }
        }
        """;

    private static readonly BuildProperties Bound = BuildProperties.Of("OrmLiteJsonCodec", "Fixture.Codec");

    [Fact(DisplayName = "AC1 a bound codec is called by the Map, the Values and the descriptor of every [JsonColumn] shape")]
    public void The_bound_codec_is_called()
    {
        var result = Generate.Run(Codec + Entity, Bound);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = Tight(result.Text);
        Assert.Contains(Tight("global::Fixture.Codec.Read<global::Fixture.Prefs>(r.GetString(o1))"), text);
        Assert.Contains(Tight("r.IsDBNull(o2) ? null : global::Fixture.Codec.Read<global::System.Collections.Generic.List<string>>(r.GetString(o2))"), text);
        Assert.Contains(Tight("r.IsDBNull(o3) ? null : global::Fixture.Codec.Read<global::Fixture.Point>(r.GetString(o3))"), text);
        Assert.Contains(Tight("global::Neemle.OrmLite.JsonColumns.Document<global::Fixture.Prefs>(e.Prefs, global::Fixture.Codec.Write<global::Fixture.Prefs>)"), text);
        Assert.Contains(Tight("global::Neemle.OrmLite.JsonColumns.Document<global::Fixture.Point>(e.Pin, global::Fixture.Codec.Write<global::Fixture.Point>)"), text);
        Assert.Contains(Tight(".JsonColumn(\"Anchor\", global::Neemle.OrmLite.JsonColumns.Writer<global::Fixture.Point>(global::Fixture.Codec.Write<global::Fixture.Point>))"), text);
        Assert.Contains(Tight(".Property(\"Prefs\", \"prefs\", Nodes.ColumnType.Json, false, false)"), text);
        Assert.Contains(Tight(".Property(\"Labels\", \"labels\", Nodes.ColumnType.Json, true, false)"), text);
    }

    [Fact(DisplayName = "AC1 arrays, tuples, nested types and nested type arguments are named structurally and compile")]
    public void Every_type_shape_is_named()
    {
        const string shapes = """
            public struct Point { public int X { get; set; } }
            public static class Holder { public sealed class Inner { public int V { get; set; } } }
            [Table("shapes")]
            public sealed class Shapes
            {
                [Key] public Guid Id { get; set; }
                [JsonColumn] public System.Collections.Generic.Dictionary<string, Point?> Map { get; set; } = new();
                [JsonColumn] public int[][]? Grid { get; set; }
                [JsonColumn] public string[,]? Board { get; set; }
                [JsonColumn] public Holder.Inner? Nested { get; set; }
                [JsonColumn] public (int A, string B) Pair { get; set; }
                [JsonColumn] public object? Anything { get; set; }
            }
            """;

        var result = Generate.Run(Codec + shapes, Bound);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = Tight(result.Text);
        Assert.Contains(Tight("Read<global::System.Collections.Generic.Dictionary<string, global::Fixture.Point?>>("), text);
        Assert.Contains(Tight("Read<int[][]>("), text);
        Assert.Contains(Tight("Read<string[,]>("), text);
        Assert.Contains(Tight("Read<global::Fixture.Holder.Inner>("), text);
        Assert.Contains(Tight("Read<global::System.ValueTuple<int, string>>("), text);
        Assert.Contains(Tight("Read<object>("), text);
    }

    [Fact(DisplayName = "AC2 no binding: ORMLITE044 names each [JsonColumn] property, and the Map and Values throw instead of writing nulls")]
    public void A_missing_binding_is_a_generator_error()
    {
        var result = Generate.Run(Entity);

        var errors = result.Diagnostics.Where(d => d.Id == "ORMLITE044").Select(d => d.GetMessage()).ToList();
        Assert.Equal(4, errors.Count);
        Assert.Contains(errors, m => m.StartsWith("'Setting.Prefs' is marked [JsonColumn]", StringComparison.Ordinal));
        Assert.All(result.Diagnostics, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Empty(result.CompileErrors);
        Assert.DoesNotContain("JsonColumns.", result.Text);
        Assert.Equal(2, CountOf(result.Flat(), "\"Setting has a [JsonColumn] property and no usable JSON codec"));
    }

    [Theory(DisplayName = "AC2 a binding that names no usable codec is ORMLITE045 with the reason")]
    [InlineData("Fixture.Nowhere", "", "is not one type this project can see (it is missing, or more than one assembly defines it)")]
    [InlineData("Fixture.Generic`1", "public static class Generic<TX> { public static string Write<T>(T v) => \"\"; public static T Read<T>(string s) => default!; }", "is generic, and a codec is a non-generic static class")]
    [InlineData("Fixture.Outer+Hidden", "public static class Outer { private static class Hidden { public static string Write<T>(T v) => \"\"; public static T Read<T>(string s) => default!; } }", "is not accessible from this assembly")]
    [InlineData("Fixture.NoWrite", "public static class NoWrite { public static T Read<T>(string s) => default!; }", "has no accessible static string Write<T>(T value)")]
    [InlineData("Fixture.WrongWrite", "public static class WrongWrite { public static object Write<T>(T v) => \"\"; public static string Write<T>(T v, int x) => \"\"; public static T Read<T>(string s) => default!; }", "has no accessible static string Write<T>(T value)")]
    [InlineData("Fixture.Instance", "public class Instance { public string Write<T>(T v) => \"\"; public T Read<T>(string s) => default!; }", "has no accessible static string Write<T>(T value)")]
    [InlineData("Fixture.NoRead", "public static class NoRead { public static string Write<T>(T v) => \"\"; }", "has no accessible static T Read<T>(string json)")]
    [InlineData("Fixture.WrongRead", "public static class WrongRead { public static string Write<T>(T v) => \"\"; public static T Read<T>(byte[] s) => default!; public static string Read<T>(string s) => \"\"; }", "has no accessible static T Read<T>(string json)")]
    [InlineData("Fixture.RefWrite", "public static class RefWrite { public static string Write<T>(ref T v) => \"\"; public static T Read<T>(string s) => default!; }", "has no accessible static string Write<T>(T value)")]
    public void An_unusable_binding_is_a_generator_error(string name, string codec, string reason)
    {
        var result = Generate.Run(codec + Entity, BuildProperties.Of("OrmLiteJsonCodec", name));

        var error = result.Single("ORMLITE045");
        Assert.Equal("The build property OrmLiteJsonCodec names '" + name + "', which " + reason + ". Name a static class with "
            + "string Write<T>(T value) and T Read<T>(string json); until then no entity with a [JsonColumn] property can be read "
            + "or written.", error.GetMessage());
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "ORMLITE044");
        Assert.Empty(result.CompileErrors);
        Assert.DoesNotContain("JsonColumns.", result.Text);
    }

    [Fact(DisplayName = "AC1 a [JsonColumn] property needs the JsonDocument capability of every provider the project targets")]
    public void A_json_column_needs_json_documents()
    {
        var manifest = string.Join("\n", Enum.GetValues<Capability>().Select(c => c + "=" + (c == Capability.JsonDocument ? "None" : "Native")));
        var result = Generate.Run(Codec + Entity,
            BuildProperties.Of(("OrmLiteJsonCodec", "Fixture.Codec"), ("OrmLiteProviders", "bare")), [new Manifest("bare", manifest)]);

        var needs = result.Diagnostics.Where(d => d.Id == "ORMLITE015").Select(d => d.GetMessage()).ToList();
        Assert.Equal(4, needs.Count);
        Assert.Contains(needs, m => m.Contains("the [JsonColumn] property 'Prefs'", StringComparison.Ordinal)
            && m.Contains("JsonDocument", StringComparison.Ordinal));
    }

    private sealed class Manifest(string provider, string text) : AdditionalText
    {
        public override string Path { get; } = "/assets/ormlite.capabilities." + provider + ".txt";

        public override Microsoft.CodeAnalysis.Text.SourceText GetText(CancellationToken cancellationToken = default) =>
            Microsoft.CodeAnalysis.Text.SourceText.From(text, System.Text.Encoding.UTF8);
    }

    [Fact(DisplayName = "AC4 a binding with no [JsonColumn] anywhere reports nothing and changes no generated member")]
    public void A_binding_without_json_columns_changes_nothing()
    {
        const string plain = "[Table(\"plain\")] public sealed class Plain { [Key] public Guid Id { get; set; } public Jsonb? Doc { get; set; } }";

        var bound = Generate.Run(plain, BuildProperties.Of("OrmLiteJsonCodec", "Fixture.Nowhere"));
        var unbound = Generate.Run(plain);

        Assert.Empty(bound.Diagnostics);
        Assert.Equal(Anonymous(unbound.Text), Anonymous(bound.Text));
        Assert.Contains("public static object?[] Values(global::Fixture.Plain e) => OrmExec.Row(e.Id, e.Doc);", bound.Flat());
    }

    private static string Tight(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", "");

    private static string Anonymous(string text) => System.Text.RegularExpressions.Regex.Replace(text, "Fixture[0-9a-f]{32}", "Fixture");

    private static int CountOf(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + 1, StringComparison.Ordinal))
            count++;
        return count;
    }
}
