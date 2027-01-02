using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// ORML-341 slice 3: runs the generator and the analyzers of src/Generator over the fixtures of this folder. A fixture
// compiles without an error unless it names the exact error ids it needs, and the generated text adds no error.
// Diagnostics are compared whole and in one canonical order: location kind, path and span, id, severity and message,
// duplicates kept.
internal static class Slice
{
    internal const string Usings = "using Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\nnamespace Fixture;\n";

    internal const string Shop = "Shop.cs";

    internal const string Nowhere = "None";

    private static readonly Lazy<MetadataReference[]> Platform = new(() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !Path.GetFileName(p).StartsWith("Neemle.", StringComparison.Ordinal))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray());

    /// <summary>The runtime's own assemblies only: none of the library, for a fixture that declares a lookalike.</summary>
    internal static IReadOnlyList<MetadataReference> WithoutTheLibrary => Platform.Value;

    internal static CSharpCompilation Compilation(
        string source, IEnumerable<MetadataReference>? references = null, string assembly = "Fixture") =>
        Compilation([(Shop, source)], references, assembly);

    internal static CSharpCompilation Compilation(
        IEnumerable<(string Path, string Text)> files, IEnumerable<MetadataReference>? references = null,
        string assembly = "Fixture") =>
        CSharpCompilation.Create(
            assembly, files.Select(f => CSharpSyntaxTree.ParseText(f.Text, path: f.Path)),
            references ?? GeneratorReferences.All,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    internal static Outcome Generate(string source, params MetadataReference[] libraries) =>
        Generate(Compilation(source, [.. GeneratorReferences.All, .. libraries]));

    internal static Outcome Generate(
        CSharpCompilation compilation, AdditionalText[]? texts = null, (string Key, string Value)[]? properties = null,
        string[]? inputErrors = null)
    {
        var input = Input(compilation, inputErrors);
        var driver = CSharpGeneratorDriver
            .Create([new OrmGenerator().AsSourceGenerator()], texts ?? [], optionsProvider: Options(properties))
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        Same(input.Select(Line), Errors(output).Select(Line));
        var run = driver.GetRunResult();
        return new Outcome(
            run.Diagnostics.Select(Line).ToList(),
            run.Results.SelectMany(r => r.GeneratedSources).Select(s => s.SyntaxTree).ToList());
    }

    internal static async Task<IReadOnlyList<string>> Analyze(
        DiagnosticAnalyzer analyzer, CSharpCompilation compilation, AdditionalText[]? texts = null,
        (string Key, string Value)[]? properties = null, string[]? inputErrors = null)
    {
        Input(compilation, inputErrors);
        var found = await compilation
            .WithAnalyzers([analyzer], new AnalyzerOptions([.. texts ?? []], Options(properties)))
            .GetAnalyzerDiagnosticsAsync();
        return found.Select(Line).ToList();
    }

    internal static BuildProperties Options((string Key, string Value)[]? properties) =>
        BuildProperties.Of([("OrmLiteRowHistory", "Off"), .. properties ?? []]);

    internal static AdditionalText Text(string file, string? text) => new TextFile("/assets/" + file, text);

    /// <summary>A manifest that states every capability as supported except the refused ones.</summary>
    internal static AdditionalText Manifest(string provider, params Capability[] refused) =>
        Text("ormlite.capabilities." + provider + ".txt", Levels(refused));

    internal static string Levels(params Capability[] refused) => string.Join(
        "\n", Enum.GetValues<Capability>().Select(c => c + "=" + (refused.Contains(c) ? "None" : "Native"))) + "\n";

    internal static string Line(Diagnostic diagnostic) => Line(
        Where(diagnostic.Location), diagnostic.Id, diagnostic.Severity,
        diagnostic.GetMessage(CultureInfo.InvariantCulture));

    internal static string Line(string where, string id, DiagnosticSeverity severity, string message) =>
        where + " | " + id + " | " + severity + " | " + message;

    internal static string Error(string where, string id, string message) =>
        Line(where, id, DiagnosticSeverity.Error, message);

    /// <summary>The place of <paramref name="spanned"/> where it follows <paramref name="before"/>; the pair is written
    /// exactly once in the source.</summary>
    internal static string At(string source, string before, string spanned, string path = Shop)
    {
        var whole = before + spanned;
        var first = source.IndexOf(whole, StringComparison.Ordinal);
        Assert.True(
            first >= 0 && source.IndexOf(whole, first + 1, StringComparison.Ordinal) < 0, "not exactly once: " + whole);
        return Span(LocationKind.SourceFile, path, first + before.Length, first + whole.Length);
    }

    internal static void Same(IEnumerable<string> expected, IEnumerable<string> actual) =>
        InOrder(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));

    internal static void InOrder(IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var want = expected.ToList();
        var got = actual.ToList();
        if (!want.SequenceEqual(got, StringComparer.Ordinal))
            Assert.Fail("expected:\n" + string.Join("\n", want) + "\nactual:\n" + string.Join("\n", got));
    }

    /// <summary>A piece of C# as its tokens, so that the layout of the generated text does not count.</summary>
    internal static string Flat(string code) => Join(SyntaxFactory.ParseTokens(code));

    internal static string Flat(SyntaxNode node) => Join(node.DescendantTokens());

    /// <summary>One expected call of a generated class, written as the member name and its arguments.</summary>
    internal static string Call(string type, string code) => type + ": " + Flat(code);

    internal static Type Internal(string name) =>
        typeof(OrmGenerator).Assembly.GetType("Neemle.OrmLite.Generator." + name, throwOnError: true)!;

    private static string Join(IEnumerable<SyntaxToken> tokens) => string.Join(" ", tokens
        .Where(t => !t.IsKind(SyntaxKind.EndOfFileToken))
        .Select(t => t.IsKind(SyntaxKind.StringLiteralToken) ? "\"" + t.ValueText + "\"" : t.Text));

    private static string Where(Location location) => location.Kind == LocationKind.None
        ? Nowhere
        : Span(location.Kind, location.SourceTree?.FilePath ?? "", location.SourceSpan.Start, location.SourceSpan.End);

    private static string Span(LocationKind kind, string path, int start, int end) =>
        string.Create(CultureInfo.InvariantCulture, $"{kind} {path} {start:D6}..{end:D6}");

    private static List<Diagnostic> Errors(Compilation compilation) =>
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

    private static List<Diagnostic> Input(CSharpCompilation compilation, string[]? expected)
    {
        var errors = Errors(compilation);
        var ids = errors.Select(e => e.Id).Order(StringComparer.Ordinal);
        if (!ids.SequenceEqual((expected ?? []).Order(StringComparer.Ordinal), StringComparer.Ordinal))
            Assert.Fail("the fixture has other compiler errors than it states:\n" + string.Join("\n", errors));
        return errors;
    }

    private sealed class TextFile(string path, string? text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText? GetText(CancellationToken cancellationToken = default) =>
            text is null ? null : SourceText.From(text, Encoding.UTF8);
    }
}

/// <summary>What one generator run reported and wrote.</summary>
internal sealed record Outcome(IReadOnlyList<string> Diagnostics, IReadOnlyList<SyntaxTree> Trees)
{
    private IEnumerable<ClassDeclarationSyntax> Classes =>
        Trees.SelectMany(t => t.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>());

    internal bool Declares(string type) => Classes.Any(c => c.Identifier.Text == type);

    internal IReadOnlyList<string> ClassNames => Classes.Select(c => c.Identifier.Text).ToList();

    internal IReadOnlyList<string> ClassesWith(string method) => Classes
        .Where(c => c.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == method))
        .Select(c => c.Identifier.Text).ToList();

    internal IReadOnlyList<MethodDeclarationSyntax> Methods(string type) =>
        Classes.Single(c => c.Identifier.Text == type).Members.OfType<MethodDeclarationSyntax>().ToList();

    /// <summary>Every call of one of the members, in the order of the generated text.</summary>
    internal IReadOnlyList<string> Calls(params string[] members) => Trees.SelectMany(tree => tree.GetRoot()
        .DescendantNodes().OfType<InvocationExpressionSyntax>()
        .Select(call => (Call: call, Member: call.Expression as MemberAccessExpressionSyntax))
        .Where(x => x.Member is not null && members.Contains(x.Member.Name.Identifier.Text))
        .OrderBy(x => x.Member!.Name.SpanStart)
        .Select(x => x.Call.Ancestors().OfType<ClassDeclarationSyntax>().First().Identifier.Text + ": "
            + x.Member!.Name.Identifier.Text + " " + Slice.Flat(x.Call.ArgumentList)))
        .ToList();
}
