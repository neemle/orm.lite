using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-361 on the Unit tier: ORMLITE016 for a capability member that is reached as a method group (a delegate
// conversion). The report is made at the method-group expression, once per conversion; a call that names the member
// still reports once, and the delegate's own Invoke reports nothing. A method group cannot show the arguments of the
// call it will take part in, so only the member's argument-independent needs are read there. The four filtered-index
// cases are PartialIndexAnalyzerRound2AttackTests.
public sealed class MethodGroupCapabilityTests
{
    private const string ForeignKey = "Func<string, string, string, string, string, MigrationBuilder>";

    private const string UniqueKey = "Func<string, string, string, bool, MigrationBuilder>";

    private const string Term = "Func<EntityDescriptor, string, bool, IndexTerm>";

    [Theory(DisplayName = "a listed member as a method group is one ORMLITE016 at the conversion")]
    [InlineData(
        "Func<string, bool, MigrationBuilder> f = b.DropFunction;", "StoredFunction", "MigrationBuilder.DropFunction")]
    [InlineData("var f = b.DropSequence;", "Sequence", "MigrationBuilder.DropSequence")]
    [InlineData("var f = b.AlterColumn;", "AlterColumn", "MigrationBuilder.AlterColumn")]
    [InlineData("var f = b.AddDecimalColumn;", "ExactDecimal", "MigrationBuilder.AddDecimalColumn")]
    [InlineData(
        "Func<IndexTerm> f = IndexTerm.Asc(\"a\").NullsFirst;", "IndexNullsOrdering", "IndexTerm.NullsFirst")]
    [InlineData("Func<string, IndexTerm> f = IndexTerm.LowerOf;", "IndexExpression", "IndexTerm.LowerOf")]
    [InlineData("Func<ColumnValue> f = ColumnValue.NewUuid;", "GeneratedUuid", "ColumnValue.NewUuid")]
    [InlineData("Func<decimal, ColumnValue> f = ColumnValue.Decimal;", "ExactDecimal", "ColumnValue.Decimal")]
    [InlineData(
        "Func<InvertedOperatorClass, IndexMethod> f = IndexMethod.Inverted;", "InvertedIndex", "IndexMethod.Inverted")]
    [InlineData(ForeignKey + " f = b.AddForeignKey;", "AlterConstraint", "MigrationBuilder.AddForeignKey")]
    public async Task A_listed_member_as_a_method_group_is_refused_at_the_conversion(
        string statement, string capability, string member)
    {
        var found = await Findings(statement, capability);

        var one = Assert.Single(found);
        Assert.Contains("'" + member + "'", one.Message, StringComparison.Ordinal);
        Assert.Contains(capability, one.Message, StringComparison.Ordinal);
        Assert.Contains("provider 'review'", one.Message, StringComparison.Ordinal);
        Assert.Equal(statement[(statement.IndexOf('=') + 1)..].Trim().TrimEnd(';'), one.Text);
    }

    [Theory(DisplayName = "a method group of a [RequiresCapability] member (static, instance, extension) is refused")]
    [InlineData("Func<int, IEnumerable<int>, bool> f = Db.AnyOf;", "ArrayParameter", "Db.AnyOf")]
    [InlineData("Func<string, Cte<T>> f = q.AsCte;", "CommonTableExpression", "Query.AsCte")]
    [InlineData("Func<int> f = \"a\".Marked;", "JsonDocument", "Extensions.Marked")]
    [InlineData("Func<string> f = \"a\".GenericMarked;", "JsonDocument", "Extensions.GenericMarked")]
    public async Task A_marked_member_as_a_method_group_is_refused_at_the_conversion(
        string statement, string capability, string member)
    {
        var found = await Findings(statement, capability);

        var one = Assert.Single(found);
        Assert.Contains("'" + member + "'", one.Message, StringComparison.Ordinal);
        Assert.Contains(capability, one.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a JSON key term and a custom field term as a method group are refused by their signatures")]
    public async Task Signature_needs_are_read_from_the_method_group()
    {
        const string JsonKey = "Func<string, string, JsonValueOrder, IndexTerm> f = IndexTerm.JsonKeyOf;";
        const string DateField = Term + " f = IndexTerm.CustomFieldOf<DateTimeOffset>;";
        const string TextField = Term + " f = IndexTerm.CustomFieldOf<string>;";

        Assert.Equal(2, (await Findings(JsonKey, "IndexExpression", "JsonDocument")).Count);
        Assert.Equal(2, (await Findings(DateField, "IndexExpression", "JsonDocument")).Count);
        Assert.Equal(2, (await Findings(TextField, "IndexExpression", "JsonDocument")).Count);
        Assert.Single(await Findings(DateField, "TypedJsonKeyIndex"));
        Assert.Empty(await Findings(TextField, "TypedJsonKeyIndex"));
        Assert.Empty(await Findings(JsonKey, "TypedJsonKeyIndex"));
    }

    [Fact(DisplayName = "a method group reports the argument-independent needs of a member, not those of an argument")]
    public async Task Argument_dependent_needs_are_left_to_the_call()
    {
        const string Column = "var f = b.AddColumn;";
        const string Key = ForeignKey + " f = b.AddForeignKey;";
        const string Unique = UniqueKey + " f = b.AddUniqueConstraint;";

        Assert.Empty(await Findings(Column, "ExactDecimal", "JsonDocument"));
        Assert.Empty(await Findings(Key, "CatalogGuard"));
        Assert.Empty(await Findings(Unique, "CatalogGuard"));
        Assert.Single(await Findings(Key, "AlterConstraint", "CatalogGuard"));
        Assert.Single(await Findings(Unique, "AlterConstraint", "CatalogGuard"));
    }

    [Fact(DisplayName = "a call is still one ORMLITE016, and a constant argument of a call still adds its own need")]
    public async Task Calls_report_once_with_their_arguments()
    {
        string[] none = ["AlterConstraint", "CatalogGuard", "ExactDecimal", "StoredFunction"];
        const string Key = "b.AddForeignKeyWithActions(\"fk\", \"t\", \"c\", \"r\", \"id\"";

        var key = await Findings(Key + ");", none);
        Assert.Equal("AlterConstraint", Assert.Single(key).Capability);
        var guarded = await Findings(Key + ", ifNotExists: true);", none);
        var needs = guarded.Select(d => d.Capability).Order(StringComparer.Ordinal);
        Assert.Equal(["AlterConstraint", "CatalogGuard"], needs);
        var column = await Findings("b.AddColumn(\"t\", \"c\", ColumnType.Decimal);", none);
        Assert.Equal("ExactDecimal", Assert.Single(column).Capability);
        var function = await Findings("b.DropFunction(\"f\");", none);
        Assert.Equal("b.DropFunction(\"f\")", Assert.Single(function).Text);
    }

    [Fact(DisplayName = "a delegate that is invoked often is reported at its conversion only, a lambda at its call")]
    public async Task A_delegate_reports_once_at_the_conversion()
    {
        const string Invoked = "var f = b.DropFunction;\n    f(\"a\", true);\n    f(\"b\", true);\n"
            + "    f.Invoke(\"c\", true);";
        const string Lambda = "Func<MigrationBuilder> f = () => b.DropFunction(\"a\");\n    f();";
        const string Created = "var f = new Func<string, bool, MigrationBuilder>(b.DropFunction);\n"
            + "    f(\"a\", true);";

        Assert.Equal("b.DropFunction", Assert.Single(await Findings(Invoked, "StoredFunction")).Text);
        Assert.Equal("b.DropFunction(\"a\")", Assert.Single(await Findings(Lambda, "StoredFunction")).Text);
        Assert.Equal("b.DropFunction", Assert.Single(await Findings(Created, "StoredFunction")).Text);
        const string Twice = "var f = b.DropFunction;\n    var g = b.DropFunction;";
        Assert.Equal(2, (await Findings(Twice, "StoredFunction")).Count);
    }

    [Fact(DisplayName = "a capable provider and a member that needs nothing are not reported as a method group")]
    public async Task Capable_providers_and_plain_members_are_not_reported()
    {
        Assert.Empty(await Findings("var f = b.DropFunction;"));
        Assert.Empty(await Findings("var f = b.DropTable;", "StoredFunction", "Sequence", "AlterConstraint"));
        Assert.Empty(await Findings("Func<string, IndexTerm> f = IndexTerm.Asc;", "IndexExpression"));
    }

    [Fact(DisplayName = "naming a member with nameof is not a conversion and is not reported")]
    public async Task Nameof_is_not_a_conversion()
    {
        Assert.Empty(await Findings("var n = nameof(MigrationBuilder.DropFunction);", "StoredFunction"));
        Assert.Empty(await Findings("var n = nameof(b.DropFunction);", "StoredFunction"));
    }

    [Theory(DisplayName = "a method group of a consumer type that reuses the library name is not an ORM operation")]
    [InlineData("void CreateIndex() { }", "Action f = new Neemle.OrmLite.MigrationBuilder().CreateIndex;")]
    [InlineData(
        "void CreateIndex(params IndexCondition[] filter) { }",
        "Action<Neemle.OrmLite.IndexCondition[]> f = new Neemle.OrmLite.MigrationBuilder().CreateIndex;")]
    public async Task A_lookalike_method_group_is_not_reported(string member, string statement)
    {
        var source = "using System;\nnamespace Neemle.OrmLite {\n  public readonly struct IndexCondition { }\n"
            + "  public sealed class MigrationBuilder {\n    public " + member + "\n  }\n}\n"
            + "public static class Consumer {\n  public static void Run() {\n    " + statement + "\n  }\n}\n";

        var (found, all) = await Analyze(source, ["PartialIndex", "StoredFunction"], includeRuntime: false);

        Assert.Empty(found);
        Assert.DoesNotContain(all, d => d.Id == "AD0001");
    }

    [Theory(DisplayName = "a consumer member under the library type name is reported neither called nor grouped")]
    [InlineData("MigrationBuilder", "DropFunction")]
    [InlineData("MigrationBuilder", "AddForeignKey")]
    [InlineData("MigrationBuilder", "AddUniqueConstraint")]
    [InlineData("IndexTerm", "LowerOf")]
    [InlineData("ColumnValue", "NewUuid")]
    [InlineData("LiveOnlyConversionDdl", "Up")]
    public async Task A_lookalike_member_is_reported_neither_called_nor_as_a_method_group(string type, string member)
    {
        var owner = "Neemle.OrmLite." + type + "." + member;
        var source = "using System;\nnamespace Neemle.OrmLite {\n  public static class " + type + " {\n"
            + "    public static void " + member + "(string value) { }\n  }\n}\n"
            + "public static class Consumer {\n  public static void Run() {\n    " + owner + "(\"a\");\n"
            + "    Action<string> f = " + owner + ";\n  }\n}\n";
        var everything = Enum.GetNames<Capability>();

        var (found, all) = await Analyze(source, everything, includeRuntime: false);

        Assert.Empty(found);
        Assert.DoesNotContain(all, d => d.Id == "AD0001");
    }

    private sealed record Finding(string Message, string Text, string Capability);

    private static async Task<List<Finding>> Findings(string statement, params string[] none)
    {
        var source = "using System;\nusing System.Collections.Generic;\nusing Neemle.OrmLite;\n"
            + "using Neemle.OrmLite.Nodes;\n"
            + "public static class Extensions {\n"
            + "  [RequiresCapability(Capability.JsonDocument)]\n"
            + "  public static int Marked(this string value) => value.Length;\n"
            + "  [RequiresCapability(Capability.JsonDocument)]\n"
            + "  public static TValue GenericMarked<TValue>(this TValue value) => value;\n}\n"
            + "public static class Consumer {\n  public static void Run<T>(MigrationBuilder b, Query<T> q) {\n    "
            + statement + "\n  }\n}\n";

        var (found, all) = await Analyze(source, none, includeRuntime: true);

        Assert.DoesNotContain(all, d => d.Id == "AD0001");
        return found;
    }

    private static async Task<(List<Finding> Found, ImmutableArray<Diagnostic> All)> Analyze(
        string source, string[] none, bool includeRuntime)
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => includeRuntime || !Path.GetFileName(p).StartsWith("Neemle.", StringComparison.Ordinal));
        if (includeRuntime) platform = platform.Append(typeof(MigrationBuilder).Assembly.Location);
        var references = platform.Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12));
        var compilation = CSharpCompilation.Create(
            "MethodGroupCapabilityConsumer", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var options = new AnalyzerOptions([new Manifest(Levels(none))], new Configuration());
        var all = await compilation.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();
        var found = all.Where(d => d.Id == "ORMLITE016")
            .Select(d => new Finding(
                d.GetMessage(), tree.GetText().ToString(d.Location.SourceSpan), CapabilityOf(d.GetMessage())))
            .ToList();
        return (found, all);
    }

    // A capability the manifest does not list is read as None, so every capability is listed and only these are None.
    private static string Levels(string[] none) =>
        string.Concat(Enum.GetValues<Capability>().Select(
            c => c + "=" + (none.Contains(c.ToString()) ? "None" : "Native") + "\n"));

    // The message reads "'Member' needs the Capability capability; ...".
    private static string CapabilityOf(string message)
    {
        const string Needs = " needs the ";
        var start = message.IndexOf(Needs, StringComparison.Ordinal) + Needs.Length;
        return message[start..message.IndexOf(' ', start)];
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
