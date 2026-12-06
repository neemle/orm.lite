using Neemle.OrmLite.Tests.Integration.ConsumerBuild;

namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-309 as a package consumer meets it, in a real `dotnet build` of the PACKED library: a [JsonColumn] builds with no
// JSON build property at all (the package registers its attribute as a Neemle.JsonLite root itself), a root list the
// consumer sets is kept (a ';' list too, and a list that names the attribute already), a type JsonLite cannot write is
// JsonLite's own build error, and a value type declared in another assembly is reached.
public sealed class JsonColumnBuildTests
{
    private const string Entity = """
        public sealed record Layout(string Theme, int Columns);

        public readonly record struct Pin(int X, int Y);

        [Table("boards")]
        public class Board
        {
            [Key] public Guid Id { get; set; }

            [JsonColumn] public Layout Layout { get; set; } = new("light", 1);

            [JsonColumn] public List<string>? Tags { get; set; }

            [JsonColumn] public Dictionary<string, int>? Counts { get; set; }

            [JsonColumn] public Pin? Anchor { get; set; }
        }
        """;

    private const string Own = """
        [AttributeUsage(AttributeTargets.Property)]
        public sealed class OwnRootAttribute : Attribute { }

        public sealed record Extra(int N);

        public class Holder
        {
            [OwnRoot] public Extra? Field { get; set; }
        }
        """;

    private static ConsumerBuild.Result Build(ConsumerBuild.Setup setup, string source, string? library = null)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        return ConsumerBuild.BuildWith(setup, source, library);
    }

    private static void AssertBuilt(ConsumerBuild.Result result)
    {
        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.True(result.AssemblyWritten);
    }

    // The JsonLite generator wrote a codec for the type, and the ORM's mapper calls the facade.
    private static void AssertCodecFor(ConsumerBuild.Result result, params string[] types)
    {
        var codecs = Directory.EnumerateFiles(result.GeneratedDirectory, "JsonLite.Codecs.g.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText).SingleOrDefault();
        Assert.True(codecs is not null, "JsonLite wrote no codec file:\n" + result.Output);
        foreach (var type in types)
            Assert.Contains(type, codecs, StringComparison.Ordinal);
        var generated = result.ReadGeneratedSources();
        Assert.Contains("global::Neemle.JsonLite.JsonCodec.Read<global::Consumer.Layout>(", generated, StringComparison.Ordinal);
        Assert.Contains("global::Neemle.JsonLite.JsonCodec.Write<global::Consumer.Layout>", generated, StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "AC1 a [JsonColumn] builds with no JSON build property, and JsonLite writes the codecs")]
    public void No_property_is_needed()
    {
        var result = Build(new(), Entity);

        AssertBuilt(result);
        AssertCodecFor(result, "Layout", "Pin");
    }

    [SkippableFact(DisplayName = "AC2 a leftover OrmLiteJsonCodec property is ignored")]
    public void A_leftover_codec_property_is_ignored()
    {
        var result = Build(new("<OrmLiteJsonCodec>Nowhere.Codec</OrmLiteJsonCodec>"), Entity);

        AssertBuilt(result);
        AssertCodecFor(result, "Layout");
    }

    [SkippableFact(DisplayName = "AC2 roots the consumer lists with ';' are kept and the ORM's is added: both get codecs")]
    public void A_semicolon_list_is_kept_and_extended()
    {
        var result = Build(new("<JsonLiteRootAttributes>Consumer.OwnRootAttribute;Other.UnusedAttribute</JsonLiteRootAttributes>"),
            Own + Entity);

        AssertBuilt(result);
        AssertCodecFor(result, "Layout", "Extra");
    }

    [SkippableFact(DisplayName = "AC2 a list that names the ORM's attribute already gets it once")]
    public void A_listed_root_is_not_added_twice()
    {
        var result = Build(new("<JsonLiteRootAttributes>Neemle.OrmLite.JsonColumnAttribute;Consumer.OwnRootAttribute</JsonLiteRootAttributes>"),
            Own + Entity);

        AssertBuilt(result);
        AssertCodecFor(result, "Layout", "Extra");
        var config = Directory.EnumerateFiles(Path.GetDirectoryName(result.GeneratedDirectory)!, "*.GeneratedMSBuildEditorConfig.editorconfig",
            SearchOption.AllDirectories).Select(File.ReadAllText).First();
        var line = config.Split('\n').Single(l => l.StartsWith("build_property.JsonLiteRootAttributes", StringComparison.Ordinal));
        Assert.Equal(1, line.Split("Neemle.OrmLite.JsonColumnAttribute").Length - 1);
        Assert.DoesNotContain(";", line, StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "AC2 the roots passed as a global property of the build are kept too")]
    public void A_global_property_is_kept()
    {
        var result = Build(new("", "JsonLiteRootAttributes=Consumer.OwnRootAttribute"), Own + Entity);

        AssertBuilt(result);
        AssertCodecFor(result, "Layout", "Extra");
    }

    [SkippableFact(DisplayName = "AC3 a [JsonColumn] type JsonLite cannot write is JsonLite's build error naming the type, with no ORM fallback")]
    public void A_tuple_is_refused_by_jsonlite()
    {
        var result = Build(new(), """
            [Table("boards")]
            public class Board
            {
                [Key] public Guid Id { get; set; }

                [JsonColumn] public (int A, string B) Pair { get; set; }
            }
            """);

        result.AssertRefusedByJsonLite("JSONLITE001", "(int A, string B)");
    }

    [SkippableFact(DisplayName = "AC3 a framework set is refused by JsonLite too, without a location")]
    public void A_set_is_refused_by_jsonlite()
    {
        var result = Build(new(), """
            [Table("boards")]
            public class Board
            {
                [Key] public Guid Id { get; set; }

                [JsonColumn] public HashSet<int> Numbers { get; set; } = [];
            }
            """);

        result.AssertRefusedByJsonLite("JSONLITE001", "HashSet");
    }

    // ORML-397 (3): every shape the docs list as refused has its own row. JsonLite reports each as JSONLITE001, naming
    // the type (measured per shape on Neemle.JsonLite 0.1.0, rechecked on 0.1.1, the id docs/entities.md names).
    [SkippableTheory(DisplayName = "AC3 a shape JsonLite does not write is JSONLITE001 naming the type, no ORMLITE id")]
    [InlineData("object", "'object'")]
    [InlineData("byte[]", "'byte[]'")]
    [InlineData("IShape", "'global::Consumer.IShape'")]
    [InlineData("int[,]", "'int[,]'")]
    [InlineData("Dictionary<int, string>", "'global::System.Collections.Generic.Dictionary<int, string>'")]
    public void A_documented_shape_is_refused_by_jsonlite(string type, string named)
    {
        var result = Build(new(), $$"""
            public interface IShape { int N { get; } }

            [Table("boards")]
            public class Board
            {
                [Key] public Guid Id { get; set; }

                [JsonColumn] public {{type}} Value { get; set; } = default!;
            }
            """);

        result.AssertRefusedByJsonLite("JSONLITE001", named);
    }

    [SkippableFact(DisplayName = "R2 a [JsonColumn] value type declared in a referenced library is reached")]
    public void A_value_type_from_a_library_is_reached()
    {
        var result = Build(new(), """
            [Table("boards")]
            public class Board
            {
                [Key] public Guid Id { get; set; }

                [JsonColumn] public Library.Theme Theme { get; set; } = new("light");
            }
            """, "public sealed record Theme(string Name);");

        AssertBuilt(result);
        Assert.Contains("global::Neemle.JsonLite.JsonCodec.Read<global::Library.Theme>(", result.ReadGeneratedSources(),
            StringComparison.Ordinal);
    }

    // ORML-395: the build says so when Neemle.JsonLite's generator is not loaded. The package's target sets the build
    // property OrmLiteJsonLiteGenerator from the analyzers the compiler is given; the ORM's generator warns
    // (ORMLITE062) for the value false and a [JsonColumn] property. NuGet hands Neemle.JsonLite's analyzer to the
    // compiler through the package's own dependency whatever the project's reference to Neemle.JsonLite excludes
    // (measured: ExcludeAssets="analyzers" and ExcludeAssets="all" on a direct reference both leave it loaded), so
    // the way to the value false is an Analyzer item that the project itself removes.
    private static ConsumerBuild.Setup NoJsonLiteAnalyzer(params string[] globals) => new("", globals)
    {
        Body = """
            <Target Name="DropJsonLiteAnalyzer" AfterTargets="ResolveLockFileAnalyzers">
              <ItemGroup>
                <Analyzer Remove="@(Analyzer)" Condition="'%(Analyzer.NuGetPackageId)' == 'Neemle.JsonLite'" />
              </ItemGroup>
            </Target>
            """,
    };

    private static string[] NotLoadedWarnings(ConsumerBuild.Result result) => result.Output.Split('\n')
        .Where(l => l.Contains("warning ORMLITE062:", StringComparison.Ordinal))
        .Select(l => l.Trim()).Distinct().ToArray();

    private static string GeneratorLine(ConsumerBuild.Result result) => Directory
        .EnumerateFiles(Path.GetDirectoryName(result.GeneratedDirectory)!,
            "*.GeneratedMSBuildEditorConfig.editorconfig", SearchOption.AllDirectories)
        .SelectMany(File.ReadAllLines)
        .Single(l => l.StartsWith("build_property.OrmLiteJsonLiteGenerator", StringComparison.Ordinal));

    [SkippableFact(DisplayName = "AC1 a build given no JsonLite analyzer ends with exit 0 and one ORMLITE062 warning")]
    public void No_jsonlite_analyzer_warns_once()
    {
        var result = Build(NoJsonLiteAnalyzer(), Entity);

        AssertBuilt(result);
        var warning = Assert.Single(NotLoadedWarnings(result));
        Assert.Contains("Fixture.cs(", warning, StringComparison.Ordinal);
        Assert.Contains("'Board.Layout' and 3 other [JsonColumn] properties", warning, StringComparison.Ordinal);
        Assert.Contains("Neemle.JsonLite's generator is not loaded", warning, StringComparison.Ordinal);
        Assert.Empty(result.Errors);
        Assert.Empty(Directory.EnumerateFiles(result.GeneratedDirectory, "JsonLite.Codecs.g.cs",
            SearchOption.AllDirectories));
        Assert.EndsWith("= false", GeneratorLine(result), StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "AC2 the default consumer, with JsonLite's analyzers, gets no ORMLITE062")]
    public void The_default_consumer_gets_no_warning()
    {
        var result = Build(new(), Entity);

        AssertBuilt(result);
        Assert.Empty(NotLoadedWarnings(result));
        Assert.DoesNotContain("ORMLITE062", result.Output, StringComparison.Ordinal);
        Assert.EndsWith("= true", GeneratorLine(result), StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "AC2 excluding the analyzers of a direct JsonLite reference leaves them loaded")]
    public void A_direct_exclusion_leaves_the_analyzer_loaded()
    {
        var setup = new ConsumerBuild.Setup
        {
            Body = "<ItemGroup><PackageReference Include=\"Neemle.JsonLite\" Version=\""
                + ConsumerBuild.JsonLiteVersion() + "\" ExcludeAssets=\"analyzers\" /></ItemGroup>",
        };
        var result = Build(setup, Entity);

        AssertBuilt(result);
        AssertCodecFor(result, "Layout");
        Assert.DoesNotContain("ORMLITE062", result.Output, StringComparison.Ordinal);
        Assert.EndsWith("= true", GeneratorLine(result), StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "AC2 a project with no [JsonColumn] gets no ORMLITE062, whatever the analyzers")]
    public void A_project_without_a_json_column_gets_no_warning()
    {
        var result = Build(NoJsonLiteAnalyzer(), """
            [Table("plain")]
            public class Plain
            {
                [Key] public Guid Id { get; set; }

                public string Name { get; set; } = "";
            }
            """);

        AssertBuilt(result);
        Assert.DoesNotContain("ORMLITE062", result.Output, StringComparison.Ordinal);
        Assert.EndsWith("= false", GeneratorLine(result), StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "AC2 the property is the target's: a global true does not hide the warning")]
    public void A_global_property_does_not_hide_the_warning()
    {
        var result = Build(NoJsonLiteAnalyzer("OrmLiteJsonLiteGenerator=true"), Entity);

        AssertBuilt(result);
        Assert.Single(NotLoadedWarnings(result));
        Assert.EndsWith("= false", GeneratorLine(result), StringComparison.Ordinal);
    }
}
