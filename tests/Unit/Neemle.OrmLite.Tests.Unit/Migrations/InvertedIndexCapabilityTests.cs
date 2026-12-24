using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-289 AC2, AC3, AC5 and CX3 on the Unit tier: the two capabilities (matrix, manifests, refusal before any statement),
// ORMLITE016 for the new members, and how the new overload binds at C# 12 (C# 13 and 14 are the consumer build's).
public sealed class InvertedIndexCapabilityTests
{
    private static readonly IndexMethod Json = IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment);

    // ORML-412 S9 (701.1): the method overload takes the first term and the rest, so the array this helper holds is split.
    private static CreateIndex Node(IndexMethod method, params IndexTerm[] terms) =>
        (CreateIndex)Assert.Single(new MigrationBuilder(PostgresProvider.Instance).CreateIndex("ix", "t", method, terms[0], terms[1..]).Nodes);

    [Fact(DisplayName = "CX3 the node asks for the expression, the typed key and the inverted capability, in that order, only when they apply")]
    public void Requires_lists()
    {
        Assert.Equal([], Node(default, "a").Requires());
        Assert.Equal([Capability.IndexExpression], Node(default, IndexTerm.LowerOf("a")).Requires());
        Assert.Equal([Capability.IndexExpression], Node(default, IndexTerm.JsonKeyOf("d", "k")).Requires());
        Assert.Equal([Capability.IndexExpression], Node(default, IndexTerm.JsonKeyOf("d", "k").NullsFirst() with { Nulls = NullsPlacement.Unspecified }).Requires());
        Assert.Equal(
            [Capability.IndexExpression, Capability.TypedJsonKeyIndex],
            Node(default, IndexTerm.JsonKeyOf("d", "k", JsonValueOrder.Number)).Requires());
        Assert.Equal(
            [Capability.IndexExpression, Capability.TypedJsonKeyIndex],
            Node(default, IndexTerm.JsonKeyOf("d", "k", JsonValueOrder.Boolean) with { Descending = true }).Requires());
        Assert.Equal([Capability.InvertedIndex], Node(Json, "a").Requires());
        Assert.Equal(
            [Capability.IndexExpression, Capability.TypedJsonKeyIndex, Capability.InvertedIndex],
            Node(IndexMethod.Inverted(InvertedOperatorClass.TrigramText), IndexTerm.JsonKeyOf("d", "k", JsonValueOrder.Number)).Requires());
    }

    [Fact(DisplayName = "CX3 the two capabilities are the two members before AlterColumn (ORML-282), ExclusiveMaintenance (ORML-141) and GeneratedUuid (ORML-285) and OnlineIndex (ORML-598, appended last), in order, and the providers and manifests state them")]
    public void Matrix_and_manifests()
    {
        var all = Enum.GetValues<Capability>();

        Assert.Equal([Capability.TypedJsonKeyIndex, Capability.InvertedIndex, Capability.AlterColumn, Capability.ExclusiveMaintenance, Capability.GeneratedUuid, Capability.OnlineIndex], all.TakeLast(6));
        Assert.Equal(Support.None, PostgresProvider.Instance.Capabilities.Of(Capability.TypedJsonKeyIndex));
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.InvertedIndex));
        Assert.Equal(Support.Emulated, SqliteProvider.Instance.Capabilities.Of(Capability.TypedJsonKeyIndex));
        Assert.Equal(Support.None, SqliteProvider.Instance.Capabilities.Of(Capability.InvertedIndex));
        Assert.Equal(["TypedJsonKeyIndex=None", "InvertedIndex=Native", "AlterColumn=Native", "ExclusiveMaintenance=Native", "GeneratedUuid=Native", "OnlineIndex=Native", "MaxIdentifierBytes=63"], PostgresProvider.Instance.Capabilities.Manifest().TakeLast(7));
        Assert.Equal(["TypedJsonKeyIndex=Emulated", "InvertedIndex=None", "AlterColumn=Emulated", "ExclusiveMaintenance=Native", "GeneratedUuid=Emulated", "OnlineIndex=None"], SqliteProvider.Instance.Capabilities.Manifest().TakeLast(6));
        Assert.Equal(PostgresProvider.Instance.Capabilities.Manifest(), Lines("src/Postgres/assets/ormlite.capabilities.postgres.txt"));
        Assert.Equal(SqliteProvider.Instance.Capabilities.Manifest(), Lines("src/Sqlite/assets/ormlite.capabilities.sqlite.txt"));
        var matrix = File.ReadAllText(RepoFile("docs/providers.md"));
        Assert.Contains("| `TypedJsonKeyIndex` |", matrix);
        Assert.Contains("| `InvertedIndex` |", matrix);
    }

    private static string[] Lines(string path) =>
        File.ReadAllLines(RepoFile(path)).Where(l => l.Length > 0).ToArray();

    private static string RepoFile(string path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return Path.Combine(d.FullName, path);
        throw new InvalidOperationException("Neemle.OrmLite.slnx not found above " + AppContext.BaseDirectory);
    }

    private sealed class InvertedUnit : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Text))
            .CreateIndex("ix_marker", "marker", IndexMethod.Inverted(InvertedOperatorClass.TrigramText), "x");
    }

    private sealed class NumberUnit : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Json))
            .CreateIndex("ix_marker", "marker", IndexTerm.JsonKeyOf("x", "k", JsonValueOrder.Number));
    }

    [Fact(DisplayName = "AC2 SQLite refuses the operations of a unit holding an inverted index by name before any is run, alone or after other versions")]
    public void Sqlite_refuses_inverted_before_any_statement()
    {
        var planner = SqliteProvider.Instance.Planner!;
        var ok = new MigrationBuilder(SqliteProvider.Instance).CreateTable("marker", t => t.Column("x", ColumnType.Text));
        var inverted = new MigrationBuilder(SqliteProvider.Instance)
            .CreateIndex("ix_marker", "marker", IndexMethod.Inverted(InvertedOperatorClass.TrigramText), "x");

        IReadOnlyList<IReadOnlyList<Node>> pending = [[.. inverted.Nodes], [.. ok.Nodes, .. inverted.Nodes]];
        foreach (var operations in pending)
        {
            var refusal = Assert.Throws<CapabilityNotSupportedException>((Action)(() => planner.Validate(operations)));

            Assert.Equal(Capability.InvertedIndex, refusal.Capability);
            Assert.Contains("ix_marker", refusal.Message);
        }
    }

    [Fact(DisplayName = "AC2 SQLite accepts a number-ordered and a boolean-ordered JSON key index and a text one")]
    public void Sqlite_accepts_typed_keys()
    {
        var builder = new MigrationBuilder(SqliteProvider.Instance)
            .CreateIndex("i1", "t", IndexTerm.JsonKeyOf("d", "k", JsonValueOrder.Number))
            .CreateIndex("i2", "t", IndexTerm.JsonKeyOf("d", "k", JsonValueOrder.Boolean))
            .CreateIndex("i3", "t", IndexTerm.JsonKeyOf("d", "k"));

        Assert.Equal(3, builder.Render(SqliteProvider.Instance).Count);
    }

    [Theory(DisplayName = "CX3 ORMLITE016 is raised for IndexMethod.Inverted and for a constant Number or Boolean JSON key term, and only for those")]
    [InlineData("var m = IndexMethod.Inverted(InvertedOperatorClass.TrigramText);", "InvertedIndex=None\n", 1, "InvertedIndex")]
    [InlineData("var m = IndexMethod.Inverted(InvertedOperatorClass.TrigramText);", "InvertedIndex=Native\n", 0, "")]
    [InlineData("var m = IndexMethod.BTree; var d = default(IndexMethod);", "InvertedIndex=None\n", 0, "")]
    [InlineData("var t = IndexTerm.JsonKeyOf(\"d\", \"k\", JsonValueOrder.Number);", "TypedJsonKeyIndex=None\nIndexExpression=Native\nJsonDocument=Native\n", 1, "TypedJsonKeyIndex")]
    [InlineData("var t = IndexTerm.JsonKeyOf(\"d\", \"k\", JsonValueOrder.Boolean);", "TypedJsonKeyIndex=None\nIndexExpression=Native\nJsonDocument=Native\n", 1, "TypedJsonKeyIndex")]
    [InlineData("var t = IndexTerm.JsonKeyOf(\"d\", \"k\", JsonValueOrder.Text);", "TypedJsonKeyIndex=None\nIndexExpression=Native\nJsonDocument=Native\n", 0, "")]
    [InlineData("var t = IndexTerm.JsonKeyOf(\"d\", \"k\");", "TypedJsonKeyIndex=None\nIndexExpression=Native\nJsonDocument=Native\n", 0, "")]
    [InlineData("var o = JsonValueOrder.Number; var t = IndexTerm.JsonKeyOf(\"d\", \"k\", o);", "TypedJsonKeyIndex=None\nIndexExpression=Native\nJsonDocument=Native\n", 0, "")]
    [InlineData("var t = IndexTerm.JsonKeyOf(\"d\", \"k\");", "IndexExpression=None\nJsonDocument=Native\n", 1, "IndexExpression")]
    [InlineData("var t = IndexTerm.JsonKeyOf(\"d\", \"k\");", "JsonDocument=None\nIndexExpression=Native\n", 1, "JsonDocument")]
    public async Task Analyzer(string body, string manifest, int expected, string named)
    {
        var found = await Findings(body, manifest);

        Assert.Equal(expected, found.Count);
        if (expected > 0) Assert.Contains(named, found[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "CX3 a type of another assembly that reuses the library's full names raises nothing")]
    public async Task Analyzer_ignores_lookalikes()
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToList();
        var fake = CSharpCompilation.Create(
            "Lookalike",
            [CSharpSyntaxTree.ParseText(
                "namespace Neemle.OrmLite { public enum JsonValueOrder { Text, Number } "
                + "public static class IndexMethod { public static void Inverted() { } } "
                + "public static class IndexTerm { public static void JsonKeyOf(string c, string k, JsonValueOrder order) { } } }")],
            platform,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        Assert.True(fake.Emit(image).Success);
        var consumer = CSharpCompilation.Create(
            "LookalikeConsumer",
            [CSharpSyntaxTree.ParseText(
                "using Neemle.OrmLite; public static class C { public static void Run() { IndexMethod.Inverted(); "
                + "IndexTerm.JsonKeyOf(\"d\", \"k\", JsonValueOrder.Number); } }")],
            [.. platform, MetadataReference.CreateFromImage(image.ToArray())],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var options = new AnalyzerOptions(
            [new Manifest("InvertedIndex=None\nTypedJsonKeyIndex=None\nIndexExpression=None\nJsonDocument=None\n")],
            new Configuration());

        var diagnostics = await consumer.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();

        Assert.DoesNotContain(diagnostics, d => d.Id == "ORMLITE016");
    }

    // The overload binds as follows at C# 12, where the compiler ignores OverloadResolutionPriority: every old shape keeps its
    // overload, the new shapes bind to the method overload, and the one shape the priority cannot save at C# 12 is a loud error.
    [Theory(DisplayName = "AC5 at C# 12 the new call shapes bind to the method overload and the old shapes keep theirs")]
    [InlineData("b.CreateIndex(\"i\", \"t\", IndexMethod.BTree, IndexTerm.Asc(\"a\"));", "IndexMethod")]
    [InlineData("b.CreateIndex(\"i\", \"t\", IndexMethod.Inverted(InvertedOperatorClass.TrigramText), \"a\", \"b\");", "IndexMethod")]
    [InlineData("b.CreateIndex(\"i\", \"t\", default(IndexMethod), IndexTerm.JsonKeyOf(\"d\", \"k\"));", "IndexMethod")]
    [InlineData("b.CreateIndex(\"i\", \"t\", \"a\", \"b\");", "String[]")]
    [InlineData("b.CreateIndex(\"i\", \"t\", IndexTerm.Asc(\"a\"), IndexTerm.Desc(\"b\"));", "IndexTerm[]")]
    [InlineData("b.CreateIndex(\"i\", \"t\", new string[] { \"a\" });", "String[]")]
    [InlineData("b.CreateIndex(\"i\", \"t\", new IndexTerm[] { IndexTerm.Asc(\"a\") });", "IndexTerm[]")]
    [InlineData("b.CreateUniqueIndex(\"i\", \"t\", \"a\");", "String[]")]
    [InlineData("b.CreateIndex(\"i\", \"t\", null, IndexTerm.Asc(\"a\"));", "IndexTerm[]")]
    public void Binding(string call, string firstTail)
    {
        var compilation = Compile(call);

        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var tree = compilation.SyntaxTrees.Single();
        var symbol = (IMethodSymbol)compilation.GetSemanticModel(tree)
            .GetSymbolInfo(tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().First()).Symbol!;
        var third = symbol.Parameters[2].Type;
        Assert.Equal(firstTail, third is IArrayTypeSymbol array ? array.ElementType.Name + "[]" : third.Name);
        if (firstTail == "IndexMethod") Assert.Equal(5, symbol.Parameters.Length);
    }

    [Fact(DisplayName = "AC5 at C# 12 the literal default followed by a term is the one shape that stops compiling, with CS0121 and never a rebind")]
    public void C12_residual()
    {
        var errors = Compile("b.CreateIndex(\"i\", \"t\", default, IndexTerm.Asc(\"a\"));")
            .GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

        Assert.Equal(["CS0121"], errors.Select(e => e.Id));
    }

    private static CSharpCompilation Compile(string body)
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var references = platform.Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var source = "using Neemle.OrmLite;\npublic static class Consumer {\n  public static void Run(MigrationBuilder b) {\n"
            + body + "\n  }\n}\n";
        return CSharpCompilation.Create(
            "InvertedIndexConsumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static async Task<List<string>> Findings(string body, string manifest)
    {
        var compilation = Compile(body);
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
        public override bool TryGetValue(string key, out string value)
        {
            value = key == "build_property.OrmLiteProviders" ? "review" : "";
            return key == "build_property.OrmLiteProviders";
        }
    }
}
