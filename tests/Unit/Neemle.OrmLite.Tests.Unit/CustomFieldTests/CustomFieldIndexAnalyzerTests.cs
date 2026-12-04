using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-312 on the generator's analyzers (Unit tier, the analyzers run in this process): ORMLITE016 names a call of
/// IndexTerm.CustomFieldOf against a provider that lacks IndexExpression, JsonDocument, and TypedJsonKeyIndex when the
/// type argument is a DateTimeOffset (the instant a PostgreSQL index cannot hold); ORMLITE060 names a type argument
/// outside the nine comparable types and a constant name outside the grammar, as it does for the query marker.
/// </summary>
public sealed class CustomFieldIndexAnalyzerTests
{
    private const string All = "TypedJsonKeyIndex=None\nIndexExpression=Native\nJsonDocument=Native\n";

    [Theory(DisplayName = "ORML-312 ORMLITE016 is raised for a DateTimeOffset custom field term against a provider without TypedJsonKeyIndex, and for no other type")]
    [InlineData("DateTimeOffset", All, 1, "TypedJsonKeyIndex")]
    [InlineData("DateTimeOffset?", All, 1, "TypedJsonKeyIndex")]
    [InlineData("string", All, 0, "")]
    [InlineData("int", All, 0, "")]
    [InlineData("int?", All, 0, "")]
    [InlineData("bool", All, 0, "")]
    [InlineData("Guid", All, 0, "")]
    [InlineData("DateOnly", All, 0, "")]
    [InlineData("long", All, 0, "")]
    [InlineData("decimal", All, 0, "")]
    [InlineData("double", All, 0, "")]
    [InlineData("DateTimeOffset", "TypedJsonKeyIndex=Emulated\nIndexExpression=Native\nJsonDocument=Native\n", 0, "")]
    [InlineData("int", "IndexExpression=None\nJsonDocument=Native\n", 1, "IndexExpression")]
    [InlineData("string", "JsonDocument=None\nIndexExpression=Native\n", 1, "JsonDocument")]
    public async Task Capability_rows(string type, string manifest, int expected, string named)
    {
        var found = await Findings($"var t = IndexTerm.CustomFieldOf<{type}>(e, \"f\");", manifest);

        Assert.Equal(expected, found.Count);
        if (expected > 0) Assert.Contains(named, found[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-312 ORMLITE016 raises nothing for a type argument that is a type parameter, and nothing for a type of another assembly that reuses the library's names")]
    public async Task No_finding_for_a_type_parameter_or_a_lookalike()
    {
        Assert.Empty(await Findings("static void Generic<T>(EntityDescriptor x) { IndexTerm.CustomFieldOf<T>(x, \"f\"); }", All));

        var consumer = Lookalike("IndexTerm.CustomFieldOf<DateTimeOffset>(null, \"f\");");

        var diagnostics = await consumer
            .WithAnalyzers([new CapabilityAnalyzer()], new AnalyzerOptions([new Manifest(All.Replace("Native", "None"))], new Configuration()))
            .GetAnalyzerDiagnosticsAsync();

        Assert.DoesNotContain(diagnostics, d => d.Id == "ORMLITE016");
    }

    // A consumer that reuses the library's full names for IndexTerm and Db, compiled WITHOUT the real library among its references
    // (with it, the call is ambiguous, CS0433, and the analyzer sees no invocation: the test would pass without proving a guard).
    // The consumer must compile clean, so the calls it makes bind to the lookalike.
    private static CSharpCompilation Lookalike(string call)
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !Path.GetFileName(p).StartsWith("Neemle.OrmLite", StringComparison.Ordinal))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToList();
        var fake = CSharpCompilation.Create(
            "Lookalike",
            [CSharpSyntaxTree.ParseText(
                "namespace Neemle.OrmLite { public static class IndexTerm { public static void CustomFieldOf<T>(object e, string n) { } }"
                + " public static class Db { public static T CustomField<T>(object e, string n) => default!; public static bool CustomFieldHas(object e, string n) => false; } }")],
            platform,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        Assert.True(fake.Emit(image).Success);
        var consumer = CSharpCompilation.Create(
            "LookalikeConsumer",
            [CSharpSyntaxTree.ParseText(
                "using System; using Neemle.OrmLite; public static class C { public static void Run() { " + call + " } }")],
            [.. platform, MetadataReference.CreateFromImage(image.ToArray())],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(consumer.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return consumer;
    }

    [Theory(DisplayName = "ORML-312 ORMLITE060 raises nothing at IndexTerm.CustomFieldOf, Db.CustomField or Db.CustomFieldHas of a consumer type that reuses the library's full names")]
    [InlineData("IndexTerm.CustomFieldOf<float>(null, \"1a\");")]
    [InlineData("IndexTerm.CustomFieldOf<System.DateTimeOffset>(null, \"1a\");")]
    [InlineData("Db.CustomField<float>(null, \"1a\");")]
    [InlineData("Db.CustomFieldHas(null, \"1a\");")]
    public async Task A_lookalike_is_not_the_librarys_for_ormlite060(string call)
    {
        var diagnostics = await Lookalike(call).WithAnalyzers([new CustomFieldsAnalyzer()]).GetAnalyzerDiagnosticsAsync();

        Assert.Empty(diagnostics);
    }

    private static IReadOnlyList<Diagnostic> Found(string body) =>
        [.. Generate.Analyze(new CustomFieldsAnalyzer(), "public static class Use { public static void Run(EntityDescriptor e) {\n" + body + "\n} }")
            .Where(d => d.Id == "ORMLITE060")];

    [Fact(DisplayName = "ORML-312 ORMLITE060 accepts every comparable type, its nullable form, a type parameter and a name that is not a constant")]
    public void Nine_types_are_accepted()
    {
        var body = string.Concat(new[]
        {
            "string", "bool", "int", "long", "decimal", "double", "System.Guid", "System.DateOnly", "System.DateTimeOffset",
            "bool?", "int?", "System.DateTimeOffset?", "string?",
        }.Select(t => $"IndexTerm.CustomFieldOf<{t}>(e, \"Name_9\", true); IndexTerm.CustomFieldOf<{t}>(e, new string('a', 3));\n"))
            + "IndexTerm.CustomFieldOf<string>(e, \"" + new string('a', 63) + "\");";

        Assert.Empty(Found(body));
    }

    [Theory(DisplayName = "ORML-312 ORMLITE060 names a type argument outside the nine, the call and the comparable list")]
    [InlineData("IndexTerm.CustomFieldOf<System.DateTime>(e, \"a\");", "IndexTerm.CustomFieldOf<System.DateTime>", "System.DateTime")]
    [InlineData("IndexTerm.CustomFieldOf<System.DateTime?>(e, \"a\");", "IndexTerm.CustomFieldOf<System.DateTime>", "System.DateTime")]
    [InlineData("IndexTerm.CustomFieldOf<float>(e, \"a\");", "IndexTerm.CustomFieldOf<float>", "float")]
    [InlineData("IndexTerm.CustomFieldOf<object>(e, \"a\");", "IndexTerm.CustomFieldOf<object>", "object")]
    [InlineData("IndexTerm.CustomFieldOf<string[]>(e, \"a\");", "IndexTerm.CustomFieldOf<string[]>", "string[]")]
    public void An_unsupported_type_is_named(string call, string shown, string type)
    {
        var found = Assert.Single(Found(call));

        Assert.Equal(DiagnosticSeverity.Error, found.Severity);
        Assert.Contains("'" + shown + "'", found.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'" + type + "' is not a type a custom field can be compared", found.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("Db.CustomField", found.GetMessage().Replace("'" + shown + "'", ""), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-312 ORMLITE060 names a constant name outside the grammar, cut short and without control characters")]
    [InlineData("IndexTerm.CustomFieldOf<int>(e, \"1a\");", "1a")]
    [InlineData("IndexTerm.CustomFieldOf<int>(e, \"\");", "")]
    [InlineData("IndexTerm.CustomFieldOf<int>(e, \"x'; DROP TABLE t; --\");", "x'; DROP TABLE t; --")]
    [InlineData("IndexTerm.CustomFieldOf<int>(e, \"a\\nb\");", "a?b")]
    public void A_bad_constant_name_is_named(string call, string name)
    {
        var found = Assert.Single(Found(call));

        Assert.Equal(DiagnosticSeverity.Error, found.Severity);
        Assert.Contains("'IndexTerm.CustomFieldOf'", found.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("the custom field name '" + name + "' is not valid", found.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-312 ORMLITE060 a bad name and a bad type in one call are two diagnostics, and another type's CustomFieldOf is not this call")]
    public void Two_defects_are_two_diagnostics()
    {
        Assert.Equal(2, Found("IndexTerm.CustomFieldOf<float>(e, \"1\");").Count);
        Assert.Empty(Found("IndexTerm.JsonKeyOf(\"c\", \"1a\"); IndexTerm.Asc(\"1a\");"));
    }

    private static CSharpCompilation Compile(string body)
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var references = platform.Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var source = "using System; using Neemle.OrmLite;\npublic static class Consumer {\n"
            + "  public static void Run(MigrationBuilder b) {\n    var e = EntityDescriptor.Of(\"I\", \"t\", true);\n"
            + body + "\n  }\n}\n";
        return CSharpCompilation.Create(
            "CustomFieldIndexConsumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static async Task<List<string>> Findings(string body, string manifest)
    {
        var diagnostics = await Compile(body)
            .WithAnalyzers([new CapabilityAnalyzer()], new AnalyzerOptions([new Manifest(manifest)], new Configuration()))
            .GetAnalyzerDiagnosticsAsync();
        return diagnostics.Where(d => d.Id == "ORMLITE016").Select(d => d.GetMessage()).ToList();
    }

    private sealed class Manifest(string text) : AdditionalText
    {
        public override string Path => "ormlite.capabilities.review.txt";

        public override SourceText? GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Configuration : AnalyzerConfigOptionsProvider
    {
        private readonly Bag _options = new();

        public override AnalyzerConfigOptions GlobalOptions => _options;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
    }

    private sealed class Bag : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = key == "build_property.OrmLiteProviders" ? "review" : "";
            return key == "build_property.OrmLiteProviders";
        }
    }
}
