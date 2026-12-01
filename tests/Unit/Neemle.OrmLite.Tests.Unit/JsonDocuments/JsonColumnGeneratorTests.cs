using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.JsonDocuments;

/// <summary>ORML-309 U1-U6: the generated code of a [JsonColumn] property calls the built-in Neemle.JsonLite codec, and only it,
/// with nothing to bind.</summary>
public sealed class JsonColumnGeneratorTests
{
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

    private const string Codec = "global::Neemle.JsonLite.JsonCodec";

    [Fact(DisplayName = "U1 the built-in codec is called by the Map, the Values and the descriptor of every [JsonColumn] shape")]
    public void The_built_in_codec_is_called()
    {
        var result = Generate.Run(Entity);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = Tight(result.Text);
        Assert.Contains(Tight(Codec + ".Read<global::Fixture.Prefs>(r.GetString(o1))"), text);
        Assert.Contains(Tight("r.IsDBNull(o2) ? null : " + Codec + ".Read<global::System.Collections.Generic.List<string>>(r.GetString(o2))"), text);
        Assert.Contains(Tight("r.IsDBNull(o3) ? null : " + Codec + ".Read<global::Fixture.Point>(r.GetString(o3))"), text);
        Assert.Contains(Tight("global::Neemle.OrmLite.JsonColumns.Document<global::Fixture.Prefs>(e.Prefs, " + Codec + ".Write<global::Fixture.Prefs>)"), text);
        Assert.Contains(Tight("global::Neemle.OrmLite.JsonColumns.Document<global::Fixture.Point>(e.Pin, " + Codec + ".Write<global::Fixture.Point>)"), text);
        Assert.Contains(Tight(".JsonColumn(\"Anchor\", global::Neemle.OrmLite.JsonColumns.Writer<global::Fixture.Point>(" + Codec + ".Write<global::Fixture.Point>))"), text);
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

        var result = Generate.Run(shapes);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = Tight(result.Text);
        Assert.Contains(Tight(Codec + ".Read<global::System.Collections.Generic.Dictionary<string, global::Fixture.Point?>>("), text);
        Assert.Contains(Tight(Codec + ".Read<int[][]>("), text);
        Assert.Contains(Tight(Codec + ".Read<string[,]>("), text);
        Assert.Contains(Tight(Codec + ".Read<global::Fixture.Holder.Inner>("), text);
        Assert.Contains(Tight(Codec + ".Read<global::System.ValueTuple<int, string>>("), text);
        Assert.Contains(Tight(Codec + ".Read<object>("), text);
    }

    [Fact(DisplayName = "U3 no build property is needed: a project that sets none builds, reports nothing and calls the codec")]
    public void No_binding_is_needed()
    {
        var result = Generate.Run(Entity);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains(Codec + ".Read<", Tight(result.Text));
        Assert.DoesNotContain("no usable JSON codec", result.Text);
        Assert.DoesNotContain("NotSupportedException", result.Text);
    }

    [Theory(DisplayName = "U3 a leftover OrmLiteJsonCodec property is ignored: the generated text is the same")]
    [InlineData("Fixture.Nowhere")]
    [InlineData("")]
    [InlineData("Fixture.Codec")]
    public void A_leftover_property_is_ignored(string value)
    {
        var without = Generate.Run(Entity);
        var with = Generate.Run(Entity, BuildProperties.Of("OrmLiteJsonCodec", value));

        Assert.Empty(with.Diagnostics);
        Assert.Equal(Anonymous(without.Text), Anonymous(with.Text));
    }

    [Theory(DisplayName = "U7 a [JsonColumn] on a scalar is ORMLITE056 at build time, nullable or not")]
    [InlineData("int?")]
    [InlineData("int")]
    [InlineData("sbyte")]
    [InlineData("byte?")]
    [InlineData("short")]
    [InlineData("ushort?")]
    [InlineData("uint")]
    [InlineData("long?")]
    [InlineData("ulong")]
    [InlineData("float?")]
    [InlineData("char")]
    [InlineData("char?")]
    [InlineData("DateOnly")]
    [InlineData("TimeOnly?")]
    [InlineData("double?")]
    [InlineData("decimal?")]
    [InlineData("bool?")]
    [InlineData("DateTime?")]
    [InlineData("string")]
    [InlineData("Guid?")]
    [InlineData("DateTimeOffset")]
    [InlineData("TimeSpan?")]
    public void A_scalar_json_column_is_refused(string type)
    {
        var result = Generate.Run("[Table(\"scalars\")] public sealed class Scalar { [Key] public Guid Id { get; set; } [JsonColumn] public " + type + " Value { get; set; } }");

        var error = result.Single("ORMLITE056");
        Assert.Contains("'Scalar.Value' holds a single value of type '", error.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("belongs in a plain column", error.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("an enum", error.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("run time", error.GetMessage(), StringComparison.Ordinal);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
    }

    [Theory(DisplayName = "U7 a [JsonColumn] on an enum, a record, a list, a dictionary or a JsonLiteValue is not refused")]
    [InlineData("Level?")]
    [InlineData("Box")]
    [InlineData("System.Collections.Generic.List<int>")]
    [InlineData("System.Collections.Generic.Dictionary<string, int>?")]
    [InlineData("Neemle.JsonLite.JsonLiteValue?")]
    public void A_document_shape_is_not_refused(string type)
    {
        var result = Generate.Run("public enum Level { Low, High } public sealed record Box(int N); "
            + "[Table(\"docs\")] public sealed class Doc { [Key] public Guid Id { get; set; } [JsonColumn] public " + type + " Value { get; set; } }");

        Assert.Empty(result.Diagnostics);
    }

    [Theory(DisplayName = "U7 a [JsonColumn] on a user type that only shares the name of a scalar is not refused")]
    [InlineData("Guid")]
    [InlineData("DateTime")]
    [InlineData("TimeSpan?")]
    public void A_look_alike_of_a_scalar_name_is_not_refused(string name)
    {
        var result = Generate.Run("namespace MyApp { public sealed class Guid { public int N { get; set; } } public sealed class DateTime { public int N { get; set; } } public sealed class TimeSpan { public int N { get; set; } } } "
            + "[Table(\"docs\")] public sealed class Doc { [Key] public Guid Id { get; set; } [JsonColumn] public MyApp." + name + " Value { get; set; } }");

        Assert.Empty(result.Diagnostics);
    }

    [Fact(DisplayName = "U4 the generator reports neither ORMLITE044 nor ORMLITE045 for any [JsonColumn] input")]
    public void The_codec_binding_diagnostics_are_retired()
    {
        var ids = typeof(Neemle.OrmLite.Generator.OrmGenerator).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
            .Where(f => f.FieldType == typeof(DiagnosticDescriptor))
            .Select(f => ((DiagnosticDescriptor)f.GetValue(null)!).Id)
            .ToList();

        Assert.NotEmpty(ids);
        Assert.DoesNotContain("ORMLITE044", ids);
        Assert.DoesNotContain("ORMLITE045", ids);
        Assert.DoesNotContain(Generate.Run(Entity).Diagnostics, d => d.Id is "ORMLITE044" or "ORMLITE045");
    }

    [Fact(DisplayName = "U5 a [JsonColumn] property needs the JsonDocument capability of every provider the project targets")]
    public void A_json_column_needs_json_documents()
    {
        var manifest = string.Join("\n", Enum.GetValues<Capability>().Select(c => c + "=" + (c == Capability.JsonDocument ? "None" : "Native")));
        var result = Generate.Run(Entity,
            BuildProperties.Of("OrmLiteProviders", "bare"), [new Manifest("bare", manifest)]);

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

    [Fact(DisplayName = "U6 an entity with only a Jsonb property is unchanged: no codec is named")]
    public void A_jsonb_only_entity_is_unchanged()
    {
        const string plain = "[Table(\"plain\")] public sealed class Plain { [Key] public Guid Id { get; set; } public Jsonb? Doc { get; set; } }";

        var result = Generate.Run(plain);

        Assert.Empty(result.Diagnostics);
        Assert.DoesNotContain("JsonCodec", result.Text);
        Assert.Contains("public static object?[] Values(global::Fixture.Plain e) => OrmExec.Row(e.Id, e.Doc);", result.Flat());
    }

    private static string Tight(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", "");

    private static string Anonymous(string text) => System.Text.RegularExpressions.Regex.Replace(text, "Fixture[0-9a-f]{32}", "Fixture");
}
