using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 CX3 U6 on the Unit tier: a term a provider cannot render is refused by name (CapabilityNotSupportedException,
// and ORMLITE016 at build time), never rewritten. No capability was added: the two shipped providers hold both.
public sealed class ColumnExpressionCapabilityTests
{
    // PostgreSQL as it renders, with the exact decimal and the JSON document taken away.
    private sealed class BareProvider : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => "bare";

        public CapabilitySet Capabilities => _inner.Capabilities
            .With(Capability.ExactDecimal, Support.None)
            .With(Capability.JsonDocument, Support.None);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    private static readonly BareProvider Bare = new();

    private static Node DeleteWhere(ColumnPredicate predicate) =>
        new Delete(new TableRef("t"), new Where(NodeList.Of([predicate.ToNode()])));

    private static Node IndexWhere(ColumnPredicate predicate) =>
        new CreateIndex("ix", "t", NodeList.Of([new ColumnRef("a")]), false, new Where(NodeList.Of([predicate.ToNode()])));

    private static readonly ColumnPredicate WithDecimal = ColumnPredicate.Less(ColumnValue.Column("a"), ColumnValue.Decimal(1.5m));

    private static readonly ColumnPredicate WithKey =
        ColumnPredicate.Equal(ColumnValue.JsonKeyValue("doc", new JsonKey("k")), ColumnValue.Text("x"));

    private static readonly ColumnPredicate Plain = ColumnPredicate.And(
        ColumnPredicate.Equal(ColumnValue.Lower(ColumnValue.Column("a")), ColumnValue.Text("x")),
        ColumnPredicate.In(ColumnValue.Length(ColumnValue.Column("a")), ColumnValue.Integer(1)),
        ColumnPredicate.IsNull(ColumnValue.Coalesce(ColumnValue.Column("a"), ColumnValue.Now())));

    [Fact(DisplayName = "ORML-280 CX3 a decimal literal requires ExactDecimal and a JSON key read requires JsonDocument, and a plain predicate requires neither")]
    public void What_each_term_requires()
    {
        Assert.Equal([Capability.ExactDecimal], StatementCompiler.RequiredBy(WithDecimal.ToNode()));
        Assert.Equal([Capability.JsonDocument], StatementCompiler.RequiredBy(WithKey.ToNode()));
        Assert.Empty(StatementCompiler.RequiredBy(Plain.ToNode()));
    }

    [Fact(DisplayName = "ORML-280 CX3 a provider without ExactDecimal refuses a decimal literal by name, in a statement and in a migration")]
    public void A_provider_without_decimals()
    {
        var statement = Assert.Throws<CapabilityNotSupportedException>(() => StatementCompiler.Compile(DeleteWhere(WithDecimal), Bare, StatementKind.Write));
        var ddl = Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Validate(IndexWhere(WithDecimal), Bare));

        Assert.True(statement.Capability == Capability.ExactDecimal);
        Assert.Equal("bare", statement.Provider);
        Assert.Equal("DecimalLit", statement.Node);
        Assert.True(ddl.Capability == Capability.ExactDecimal);
        Assert.Equal("DecimalLit", ddl.Node);
    }

    [Fact(DisplayName = "ORML-280 CX3 a provider without JsonDocument refuses a JSON key read by name, in a statement and in a migration")]
    public void A_provider_without_json()
    {
        var statement = Assert.Throws<CapabilityNotSupportedException>(() => StatementCompiler.Compile(DeleteWhere(WithKey), Bare, StatementKind.Write));
        var ddl = Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Validate(IndexWhere(WithKey), Bare));

        Assert.True(statement.Capability == Capability.JsonDocument);
        Assert.Equal("Comparable", statement.Node);
        Assert.True(ddl.Capability == Capability.JsonDocument);
        Assert.Equal("Comparable", ddl.Node);
    }

    [Fact(DisplayName = "ORML-280 CX3 a predicate that needs neither runs on the provider without them")]
    public void A_plain_predicate_needs_nothing()
    {
        var statement = StatementCompiler.Compile(DeleteWhere(Plain), Bare, StatementKind.Write);

        Assert.Contains("lower(\"a\")", statement.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-280 CX3 both shipped providers hold ExactDecimal and JsonDocument, so both accept every shape")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void The_shipped_providers_accept(string which)
    {
        ISqlProvider provider = which == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

        Assert.NotEqual(Support.None, provider.Capabilities.Of(Capability.ExactDecimal));
        Assert.NotEqual(Support.None, provider.Capabilities.Of(Capability.JsonDocument));
        StatementCompiler.Compile(DeleteWhere(WithDecimal), provider, StatementKind.Write);
        StatementCompiler.Compile(DeleteWhere(WithKey), provider, StatementKind.Write);
        DdlCompiler.Validate(IndexWhere(WithDecimal), provider);
    }

    [Fact(DisplayName = "ORML-280 CX3 the capability enum was not appended to: its last member is still the one before this item")]
    public void No_capability_was_added()
    {
        // ORML-285 appended GeneratedUuid after it; ORML-280 itself added nothing, so ExclusiveMaintenance is followed by that one only.
        var all = Enum.GetValues<Capability>();
        Assert.Equal(Capability.GeneratedUuid, all.Max());
        Assert.Equal(Capability.ExclusiveMaintenance, all.OrderDescending().ElementAt(1));
    }

    private const string Body = """
        var d = ColumnValue.Decimal(1.5m);
        var k = ColumnValue.JsonKeyValue("doc", new JsonKey("k"));
        var plain = ColumnPredicate.Equal(ColumnValue.Column("a"), ColumnValue.Integer(1));
        ColumnPredicate c = IndexCondition.Null("a");
        """;

    [Fact(DisplayName = "ORML-280 CX3 ORMLITE016 names ColumnValue.Decimal for ExactDecimal and ColumnValue.JsonKeyValue for JsonDocument, once each, and nothing else")]
    public async Task The_builder_calls_are_diagnosed()
    {
        var found = await Findings(Body, "ExactDecimal=None\nJsonDocument=None\n");

        Assert.Equal(2, found.Count);
        Assert.Single(found, m => m.Contains("'ColumnValue.Decimal'", StringComparison.Ordinal) && m.Contains("ExactDecimal", StringComparison.Ordinal));
        Assert.Single(found, m => m.Contains("'ColumnValue.JsonKeyValue'", StringComparison.Ordinal) && m.Contains("JsonDocument", StringComparison.Ordinal));
        Assert.All(found, m => Assert.Contains("provider 'review'", m, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "ORML-280 CX3 ORMLITE016 is silent when the provider holds the capability")]
    public async Task A_capable_provider_is_not_diagnosed() =>
        Assert.Empty(await Findings(Body, "ExactDecimal=Native\nJsonDocument=Emulated\n"));

    [Fact(DisplayName = "ORML-280 CX3 ORMLITE016 for one capability leaves the other member alone")]
    public async Task One_capability_at_a_time()
    {
        Assert.Single(await Findings(Body, "ExactDecimal=None\nJsonDocument=Native\n"));
        Assert.Single(await Findings(Body, "ExactDecimal=Native\nJsonDocument=None\n"));
    }

    private static async Task<List<string>> Findings(string body, string manifest)
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var references = platform.Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var source = "using Neemle.OrmLite;\npublic static class Consumer {\n  public static void Run() {\n" + body + "\n  }\n}\n";
        var compilation = CSharpCompilation.Create(
            "ColumnExpressionCapabilityConsumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var options = new AnalyzerOptions([new Manifest(manifest)], new Configuration());
        var diagnostics = await compilation
            .WithAnalyzers([new CapabilityAnalyzer()], options)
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
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = key == "build_property.OrmLiteProviders" ? "review" : null;
            return value is not null;
        }
    }
}
