using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-412 S2 on the Unit tier: ORMLITE063 (a warning) for a call whose capability need depends on an argument that is not
// a constant, against a provider whose manifest says None. ORMLITE016 stays an error and exact: it is raised only for what a
// constant says. Every capability is listed in the manifest here, Native unless the case names another level.
public sealed class NonConstantArgumentWarningTests
{
    private const string Json = "JsonValueOrder";

    private static string[] Ids(ImmutableArray<Diagnostic> all, string id) =>
        [.. all.Where(d => d.Id == id).Select(d => d.GetMessage())];

    [Theory(DisplayName = "S2 AC1 a JsonKeyOf order that is not a constant warns for a provider that refuses the typed key index")]
    [InlineData("var o = JsonValueOrder.Number; IndexTerm.JsonKeyOf(\"d\", \"k\", o);")]
    [InlineData("IndexTerm.JsonKeyOf(\"d\", \"k\", order);")]
    [InlineData("IndexTerm.JsonKeyOf(\"d\", \"k\", (JsonValueOrder)System.Environment.TickCount);")]
    public async Task A_non_constant_order_warns(string statement)
    {
        var all = await Analyze(statement, "TypedJsonKeyIndex=None");

        var warning = Assert.Single(Ids(all, "ORMLITE063"));
        Assert.Contains("'IndexTerm.JsonKeyOf'", warning, StringComparison.Ordinal);
        Assert.Contains("TypedJsonKeyIndex", warning, StringComparison.Ordinal);
        Assert.Contains("provider 'review'", warning, StringComparison.Ordinal);
        Assert.Empty(Ids(all, "ORMLITE016"));
        Assert.Equal(DiagnosticSeverity.Warning, all.Single(d => d.Id == "ORMLITE063").Severity);
    }

    [Theory(DisplayName = "S2 AC2 the same call is silent for a provider that has the capability, natively or by emulation")]
    [InlineData("Native")]
    [InlineData("Emulated")]
    public async Task A_provider_that_has_it_is_not_warned(string level)
    {
        var all = await Analyze("IndexTerm.JsonKeyOf(\"d\", \"k\", order);", "TypedJsonKeyIndex=" + level);

        Assert.Empty(Ids(all, "ORMLITE063"));
        Assert.Empty(Ids(all, "ORMLITE016"));
    }

    [Theory(DisplayName = "S2 AC3 a constant order, an omitted order and a method group report nothing as ORMLITE063")]
    [InlineData("IndexTerm.JsonKeyOf(\"d\", \"k\", JsonValueOrder.Text);")]
    [InlineData("IndexTerm.JsonKeyOf(\"d\", \"k\");")]
    [InlineData("const JsonValueOrder fixedOrder = JsonValueOrder.Text; IndexTerm.JsonKeyOf(\"d\", \"k\", fixedOrder);")]
    [InlineData("Func<string, string, JsonValueOrder, IndexTerm> f = IndexTerm.JsonKeyOf;")]
    public async Task A_known_or_absent_argument_is_silent(string statement)
    {
        var all = await Analyze(statement, "TypedJsonKeyIndex=None");

        Assert.Empty(Ids(all, "ORMLITE063"));
        Assert.Empty(Ids(all, "ORMLITE016"));
    }

    [Theory(DisplayName = "S2 AC3 a constant Number or Boolean order stays ORMLITE016 alone, with no ORMLITE063 beside it")]
    [InlineData("Number")]
    [InlineData("Boolean")]
    public async Task A_constant_typed_order_is_the_error_alone(string order)
    {
        var all = await Analyze("IndexTerm.JsonKeyOf(\"d\", \"k\", JsonValueOrder." + order + ");", "TypedJsonKeyIndex=None");

        Assert.Single(Ids(all, "ORMLITE016"));
        Assert.Empty(Ids(all, "ORMLITE063"));
        Assert.Equal(DiagnosticSeverity.Error, all.Single(d => d.Id == "ORMLITE016").Severity);
    }

    [Theory(DisplayName = "S2 AC4 an AddColumn type that is not a constant warns once for each capability the provider refuses")]
    [InlineData("JsonDocument", 1)]
    [InlineData("ExactDecimal", 1)]
    public async Task A_non_constant_column_type_warns(string none, int expected)
    {
        var all = await Analyze("b.AddColumn(\"t\", \"c\", columnType);", none + "=None");

        var warnings = Ids(all, "ORMLITE063");
        Assert.Equal(expected, warnings.Length);
        Assert.Contains(none, warnings[0], StringComparison.Ordinal);
        Assert.Contains("a column type that is not a constant", warnings[0], StringComparison.Ordinal);
        Assert.Empty(Ids(all, "ORMLITE016"));
    }

    [Fact(DisplayName = "S2 AC4 both capabilities refused is two warnings, none refused is none, and a constant type is ORMLITE016 only")]
    public async Task Column_type_cases()
    {
        Assert.Equal(2, Ids(await Analyze("b.AddColumn(\"t\", \"c\", columnType);", "JsonDocument=None", "ExactDecimal=None"), "ORMLITE063").Length);
        Assert.Empty(Ids(await Analyze("b.AddColumn(\"t\", \"c\", columnType);"), "ORMLITE063"));
        var constant = await Analyze("b.AddColumn(\"t\", \"c\", ColumnType.Json);", "JsonDocument=None");
        Assert.Single(Ids(constant, "ORMLITE016"));
        Assert.Empty(Ids(constant, "ORMLITE063"));
        Assert.Empty(Ids(await Analyze("b.AddColumn(\"t\", \"c\", ColumnType.Text);", "JsonDocument=None"), "ORMLITE063"));
    }

    [Theory(DisplayName = "S2 AC5 an ifNotExists that is not a constant warns for CatalogGuard on each of the three adds; a constant or an omitted one does not")]
    [InlineData("b.AddForeignKeyWithActions(\"n\", \"t\", \"c\", \"r\", \"i\", null, null, flag);", true)]
    [InlineData("b.AddUniqueConstraint(\"t\", \"n\", \"c\", flag);", true)]
    [InlineData("b.AddCheckConstraint(\"t\", \"n\", ColumnPredicate.IsNotNull(ColumnValue.Column(\"t\", \"c\")), flag);", true)]
    [InlineData("b.AddUniqueConstraint(\"t\", \"n\", \"c\", false);", false)]
    [InlineData("b.AddUniqueConstraint(\"t\", \"n\", \"c\");", false)]
    public async Task A_non_constant_guard_warns(string statement, bool warns)
    {
        var all = await Analyze(statement, "CatalogGuard=None");

        var warnings = Ids(all, "ORMLITE063");
        Assert.Equal(warns ? 1 : 0, warnings.Length);
        if (warns) Assert.Contains("an ifNotExists that is not a constant", warnings[0], StringComparison.Ordinal);
        Assert.Empty(Ids(all, "ORMLITE016"));
    }

    [Fact(DisplayName = "S2 AC5 a constant true ifNotExists stays ORMLITE016 alone")]
    public async Task A_constant_true_guard_is_the_error_alone()
    {
        var all = await Analyze("b.AddUniqueConstraint(\"t\", \"n\", \"c\", true);", "CatalogGuard=None");

        Assert.Single(Ids(all, "ORMLITE016"));
        Assert.Empty(Ids(all, "ORMLITE063"));
    }

    [Theory(DisplayName = "S2 AC6 CustomFieldOf with a type parameter of the caller warns; a closed type does not; "
        + "a closed DateTimeOffset is ORMLITE016 alone")]
    [InlineData("IndexTerm.CustomFieldOf<T>(entity, \"f\");", 1, 0)]
    [InlineData("IndexTerm.CustomFieldOf<T?>(entity, \"f\");", 1, 0)]
    [InlineData("IndexTerm.CustomFieldOf<string>(entity, \"f\");", 0, 0)]
    [InlineData("IndexTerm.CustomFieldOf<DateTimeOffset>(entity, \"f\");", 0, 1)]
    public async Task Custom_field_type_parameter(string statement, int warnings, int errors)
    {
        var all = await Analyze(statement, "TypedJsonKeyIndex=None");

        var found = Ids(all, "ORMLITE063");
        Assert.Equal(warnings, found.Length);
        if (warnings > 0)
            Assert.Contains("a type argument that is a type parameter of the caller", found[0], StringComparison.Ordinal);
        Assert.Equal(errors, Ids(all, "ORMLITE016").Length);
    }

    [Theory(DisplayName = "S2 AC6 a type parameter that is a reference type by its constraints is silent; "
        + "any other one warns")]
    [InlineData("where T : class", 0)]
    [InlineData("where T : SomeClass", 0)]
    [InlineData("where T : struct", 1)]
    [InlineData("where T : IFormattable", 1)]
    [InlineData("where T : struct, IFormattable", 1)]
    [InlineData("where T : U where U : class", 0)]
    [InlineData("where T : U where U : SomeClass", 0)]
    [InlineData("where T : U where U : IFormattable", 1)]
    [InlineData("where T : U where U : V where V : class", 0)]
    [InlineData("where T : U where U : V where V : IFormattable", 1)]
    [InlineData("", 1)]
    public async Task Custom_field_constrained_type_parameter(string constraint, int warnings)
    {
        var source = "using System;\nusing Neemle.OrmLite;\npublic class SomeClass { }\n"
            + "public static class Consumer {\n"
            + "  public static void Run<T, U, V>(EntityDescriptor entity) " + constraint
            + " {\n    IndexTerm.CustomFieldOf<T>(entity, \"f\");\n  }\n}\n";

        var all = await AnalyzeSource(source, ["TypedJsonKeyIndex=None"], includeRuntime: true);

        Assert.Equal(warnings, Ids(all, "ORMLITE063").Length);
    }

    [Theory(DisplayName = "S2 a capability is never reported by both ORMLITE016 and ORMLITE063 for one call")]
    [InlineData("IndexTerm.JsonKeyOf(\"d\", \"k\", order);")]
    [InlineData("IndexTerm.JsonKeyOf(\"d\", \"k\", JsonValueOrder.Number);")]
    [InlineData("b.AddColumn(\"t\", \"c\", columnType);")]
    [InlineData("b.AddColumn(\"t\", \"c\", ColumnType.Json);")]
    [InlineData("b.AddUniqueConstraint(\"t\", \"n\", \"c\", flag);")]
    [InlineData("b.AddUniqueConstraint(\"t\", \"n\", \"c\", true);")]
    [InlineData("IndexTerm.CustomFieldOf<T>(entity, \"f\");")]
    [InlineData("IndexTerm.CustomFieldOf<DateTimeOffset>(entity, \"f\");")]
    public async Task MaybeNeeds_and_Of_never_meet(string statement)
    {
        var all = await Analyze(statement, [.. Enum.GetNames<Capability>().Select(n => n + "=None")]);

        var errors = all.Where(d => d.Id == "ORMLITE016").Select(Reported).ToHashSet();
        var warnings = all.Where(d => d.Id == "ORMLITE063").Select(Reported).ToHashSet();
        Assert.NotEmpty(errors.Concat(warnings));
        Assert.Empty(errors.Intersect(warnings));
    }

    // The call (its span) and the capability a report names: "the X capability" in both messages.
    private static (TextSpan Call, string Capability) Reported(Diagnostic d) =>
        (d.Location.SourceSpan, System.Text.RegularExpressions.Regex.Match(d.GetMessage(), @"the (\w+) capability").Groups[1].Value);

    [Fact(DisplayName = "S2 AC7 a call is reported once for each capability and provider, not once for each argument")]
    public async Task One_report_for_each_capability_and_provider()
    {
        var all = await Analyze(
            "IndexTerm.JsonKeyOf(\"d\", \"k\", order); IndexTerm.JsonKeyOf(\"d\", \"k\", order);", "TypedJsonKeyIndex=None");

        Assert.Equal(2, Ids(all, "ORMLITE063").Length);
    }

    [Fact(DisplayName = "S2 AC8 a member of a type of the consumer that reuses the library's names is not warned about")]
    public async Task A_lookalike_is_silent()
    {
        var source = "using System;\nnamespace Neemle.OrmLite {\n  public enum JsonValueOrder { Text, Number }\n"
            + "  public static class IndexTerm { public static void JsonKeyOf(string c, string k, JsonValueOrder order) { } }\n}\n"
            + "public static class Consumer {\n  public static void Run(Neemle.OrmLite.JsonValueOrder o) {\n"
            + "    Neemle.OrmLite.IndexTerm.JsonKeyOf(\"d\", \"k\", o);\n  }\n}\n";

        var all = await AnalyzeSource(source, ["TypedJsonKeyIndex=None"], includeRuntime: false);

        Assert.Empty(Ids(all, "ORMLITE063"));
        Assert.DoesNotContain(all, d => d.Id == "AD0001");
    }

    private static Task<ImmutableArray<Diagnostic>> Analyze(string statement, params string[] levels) =>
        AnalyzeSource(
            "using System;\nusing Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\n"
            + "public static class Consumer {\n"
            + "  public static void Run<T>(MigrationBuilder b, EntityDescriptor entity, " + Json + " order, ColumnType columnType, bool flag) where T : struct {\n    "
            + statement + "\n  }\n}\n",
            levels, includeRuntime: true);

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeSource(string source, string[] levels, bool includeRuntime)
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => includeRuntime || !Path.GetFileName(p).StartsWith("Neemle.", StringComparison.Ordinal));
        if (includeRuntime) platform = platform.Append(typeof(MigrationBuilder).Assembly.Location);
        var references = platform.Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var compilation = CSharpCompilation.Create(
            "NonConstantArgumentConsumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var options = new AnalyzerOptions([new Manifest(Levels(levels))], new Configuration());
        var all = await compilation.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();
        Assert.DoesNotContain(all, d => d.Id == "AD0001");
        return all;
    }

    // Every capability is listed (a capability the manifest does not list is read as None): Native unless a "Name=Level" says
    // otherwise.
    private static string Levels(string[] overrides)
    {
        var given = overrides.Select(o => o.Split('=')).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);
        return string.Concat(Enum.GetValues<Capability>().Select(
            c => c + "=" + (given.TryGetValue(c.ToString(), out var level) ? level : "Native") + "\n"));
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
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = key == "build_property.OrmLiteProviders" ? "review" : null;
            return value is not null;
        }
    }
}
