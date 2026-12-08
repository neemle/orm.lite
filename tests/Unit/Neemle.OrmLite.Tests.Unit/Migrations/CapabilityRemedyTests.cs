using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-401 on the Unit tier: the sentence that ends ORMLITE016 is chosen by capability. A member with a sibling keeps
// "Use another member or take the provider out of OrmLiteProviders"; a member that nothing else can stand in for is
// told the two ways out that remain (take the provider out, or guard the call and suppress ORMLITE016 around it).
// The held reviewer case for the two comment members is CommentDiagnosticAdviceTests.
public sealed class CapabilityRemedyTests
{
    private const string Guard =
        "Take 'review' out of OrmLiteProviders, or guard the call for that provider and suppress ORMLITE016 around it.";

    private const string Sibling = "Use another member or take 'review' out of OrmLiteProviders.";

    [Theory(DisplayName = "a member that no other member can replace is told to take the provider out or to guard "
        + "the call")]
    [InlineData("b.SetTableComment(\"t\", \"x\");", "ObjectComment", "MigrationBuilder.SetTableComment")]
    [InlineData("b.SetColumnComment(\"t\", \"c\", \"x\");", "ObjectComment", "MigrationBuilder.SetColumnComment")]
    [InlineData("b.DropFunction(\"f\");", "StoredFunction", "MigrationBuilder.DropFunction")]
    [InlineData("b.CreateView(new ViewDefinition(\"v\", null!));", "ObjectMarker", "MigrationBuilder.CreateView")]
    [InlineData("b.CreateSequence(\"s\");", "Sequence", "MigrationBuilder.CreateSequence")]
    [InlineData("b.AlterColumn(\"t\", \"c\", c => c.SetNotNull());", "AlterColumn", "MigrationBuilder.AlterColumn")]
    [InlineData("b.DropConstraint(\"t\", \"n\", true);", "AlterConstraint", "MigrationBuilder.DropConstraint")]
    public async Task A_member_without_a_sibling_gets_the_guard_remedy(
        string statement, string capability, string member)
    {
        var message = Assert.Single(await Messages(statement, capability));

        Assert.StartsWith(
            "'" + member + "' needs the " + capability + " capability; provider 'review' does not support it. ",
            message, StringComparison.Ordinal);
        Assert.EndsWith(Guard, message, StringComparison.Ordinal);
        Assert.DoesNotContain("another member", message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a member that has a sibling keeps the advice to use another member")]
    [InlineData("b.CreateIndex(\"i\", \"t\", new[] { \"a\" }, IndexCondition.Null(\"d\"));", "PartialIndex")]
    [InlineData("b.AddColumn(\"t\", \"c\", ColumnType.Decimal);", "ExactDecimal")]
    [InlineData("b.AddForeignKeyWithActions(\"fk\", \"t\", \"c\", \"r\", \"id\", ifNotExists: true);", "CatalogGuard")]
    [InlineData("IndexTerm.Asc(\"a\").NullsFirst();", "IndexNullsOrdering")]
    [InlineData("var found = Db.AnyOf(1, new[] { 1 });", "ArrayParameter")]
    public async Task A_member_with_a_sibling_keeps_the_sibling_remedy(string statement, string capability)
    {
        var message = Assert.Single(await Messages(statement, capability));

        Assert.Contains(" needs the " + capability + " capability; provider 'review' does not support it. ", message);
        Assert.EndsWith(Sibling, message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "one call that needs a capability of each kind reports each with its own remedy")]
    public async Task One_call_reports_each_capability_with_its_own_remedy()
    {
        const string Call = "b.AddForeignKeyWithActions(\"fk\", \"t\", \"c\", \"r\", \"id\", ifNotExists: true);";

        var messages = await Messages(Call, "AlterConstraint", "CatalogGuard");

        Assert.Equal(2, messages.Count);
        Assert.Single(messages, m => m.Contains("AlterConstraint", StringComparison.Ordinal) && m.EndsWith(Guard));
        Assert.Single(messages, m => m.Contains("CatalogGuard", StringComparison.Ordinal) && m.EndsWith(Sibling));
    }

    [Fact(DisplayName = "a method group of a member without a sibling is told the guard remedy as well")]
    public async Task A_method_group_gets_the_remedy_of_its_capability()
    {
        var message = Assert.Single(await Messages("var f = b.DropFunction;", "StoredFunction"));

        Assert.EndsWith(Guard, message, StringComparison.Ordinal);
    }

    private static async Task<List<string>> Messages(string statement, params string[] none)
    {
        var source = "using System;\nusing Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\n"
            + "public static class Consumer {\n"
            + "  public static void Run(MigrationBuilder b) {\n    " + statement + "\n  }\n}\n";
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var compilation = CSharpCompilation.Create(
            "CapabilityRemedyConsumer", [CSharpSyntaxTree.ParseText(source)], platform,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var options = new AnalyzerOptions([new Manifest(Levels(none))], new Configuration());
        var all = await compilation.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();

        Assert.DoesNotContain(all, d => d.Id == "AD0001");
        return all.Where(d => d.Id == "ORMLITE016").Select(d => d.GetMessage()).ToList();
    }

    // A capability the manifest does not list is read as None, so every capability is listed and only these are None.
    private static string Levels(string[] none) =>
        string.Concat(Enum.GetValues<Capability>().Select(
            c => c + "=" + (none.Contains(c.ToString()) ? "None" : "Native") + "\n"));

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
