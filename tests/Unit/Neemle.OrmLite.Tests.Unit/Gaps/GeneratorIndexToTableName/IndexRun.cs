using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: runs the two generators of src/Generator over one fixture. A fixture compiles without an error
// unless it names the exact error ids it needs, and the generated text adds no error. Diagnostics are kept whole, in
// the order the generators give them, duplicates included, so a generator crash or an unstated report fails a test.
internal static class IndexRun
{
    internal const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\n"
        + "namespace Fixture;\n";

    internal const string Shop = "Shop.cs";

    internal const string Nowhere = "None";

    internal static CSharpCompilation Compilation(
        string source, IEnumerable<MetadataReference>? libraries = null, string? assembly = "Fixture") =>
        Compilation([(Shop, source)], libraries, assembly);

    internal static CSharpCompilation Compilation(
        IEnumerable<(string Path, string Text)> files, IEnumerable<MetadataReference>? libraries = null,
        string? assembly = "Fixture") =>
        CSharpCompilation.Create(
            assembly, files.Select(f => CSharpSyntaxTree.ParseText(f.Text, path: f.Path)),
            [.. GeneratorReferences.All, .. libraries ?? []],
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    internal static IndexOutcome Generate(string source, params string[] inputErrors) =>
        Generate(Compilation(source), inputErrors: inputErrors);

    internal static IndexOutcome Generate(
        CSharpCompilation compilation, AdditionalText[]? texts = null, AnalyzerConfigOptionsProvider? options = null,
        string[]? inputErrors = null)
    {
        var input = Errors(compilation);
        InOrder((inputErrors ?? []).Order(StringComparer.Ordinal), input.Select(e => e.Id).Order(StringComparer.Ordinal));
        var driver = CSharpGeneratorDriver
            .Create([new OrmGenerator().AsSourceGenerator(), new MigrationGenerator().AsSourceGenerator()],
                texts ?? [], optionsProvider: options ?? Options())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        InOrder(
            input.Select(Line).Order(StringComparer.Ordinal),
            Errors(output).Select(Line).Order(StringComparer.Ordinal));
        var run = driver.GetRunResult();
        return new IndexOutcome(
            run.Diagnostics.Select(Line).ToList(),
            run.Results.SelectMany(r => r.GeneratedSources).Select(s => s.SyntaxTree).ToList());
    }

    internal static AnalyzerConfigOptionsProvider Options(params (string Key, string Value)[] properties) =>
        BuildProperties.Of([("OrmLiteRowHistory", "Off"), .. properties]);

    internal static string Line(Diagnostic diagnostic) => Where(diagnostic.Location) + " | " + diagnostic.Id + " | "
        + diagnostic.Severity + " | " + diagnostic.GetMessage(CultureInfo.InvariantCulture);

    internal static string Error(string where, string id, string message) => where + " | " + id + " | Error | " + message;

    internal static string Warning(string where, string id, string message) =>
        where + " | " + id + " | Warning | " + message;

    /// <summary>The place of <paramref name="spanned"/> where it follows <paramref name="before"/>; the pair is written
    /// exactly once in the source.</summary>
    internal static string At(string source, string before, string spanned, string path = Shop)
    {
        var whole = before + spanned;
        var first = source.IndexOf(whole, StringComparison.Ordinal);
        Assert.True(
            first >= 0 && source.IndexOf(whole, first + 1, StringComparison.Ordinal) < 0, "not exactly once: " + whole);
        return Span(path, first + before.Length, first + whole.Length);
    }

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

    private static string Join(IEnumerable<SyntaxToken> tokens) => string.Join(" ", tokens
        .Where(t => !t.IsKind(SyntaxKind.EndOfFileToken))
        .Select(t => t.IsKind(SyntaxKind.StringLiteralToken) ? "\"" + t.ValueText + "\"" : t.Text));

    private static string Where(Location location) => location.Kind == LocationKind.None
        ? Nowhere
        : Span(location.SourceTree?.FilePath ?? location.Kind.ToString(), location.SourceSpan.Start,
            location.SourceSpan.End);

    private static string Span(string path, int start, int end) =>
        string.Create(CultureInfo.InvariantCulture, $"{path} {start:D6}..{end:D6}");

    private static List<Diagnostic> Errors(Compilation compilation) =>
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
}

/// <summary>What one run of the two generators reported and wrote.</summary>
internal sealed record IndexOutcome(IReadOnlyList<string> Diagnostics, IReadOnlyList<SyntaxTree> Trees)
{
    private IEnumerable<ClassDeclarationSyntax> Classes =>
        Trees.SelectMany(t => t.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>());

    internal void Reports(params string[] expected) => IndexRun.InOrder(expected, Diagnostics);

    internal bool Declares(string type) => Classes.Any(c => c.Identifier.Text == type);

    private ClassDeclarationSyntax Class(string type) => Assert.Single(Classes, c => c.Identifier.Text == type);

    /// <summary>The initial value of the one field of that name, as tokens.</summary>
    internal string Field(string type, string name) => IndexRun.Flat(Assert.Single(
        Class(type).Members.OfType<FieldDeclarationSyntax>().SelectMany(f => f.Declaration.Variables),
        v => v.Identifier.Text == name).Initializer!.Value);

    /// <summary>The whole text of the one method with that name and those parameter types.</summary>
    internal string Method(string type, string name, params string[] parameterTypes) => IndexRun.Flat(Assert.Single(
        Class(type).Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.Text == name
            && m.ParameterList.Parameters.Select(p => IndexRun.Flat(p.Type!))
                .SequenceEqual(parameterTypes.Select(IndexRun.Flat), StringComparer.Ordinal)));

    internal IReadOnlyList<string> MethodNames(string type) =>
        Class(type).Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text).ToList();

    /// <summary>Every call of one of the members, whole, in the order of the generated text.</summary>
    internal IReadOnlyList<string> Calls(params string[] members) => Trees.SelectMany(tree => tree.GetRoot()
        .DescendantNodes().OfType<InvocationExpressionSyntax>()
        .Where(call => call.Expression is MemberAccessExpressionSyntax member
            && members.Contains(member.Name.Identifier.Text))
        .OrderBy(call => ((MemberAccessExpressionSyntax)call.Expression).Name.SpanStart)
        .Select(call => ((MemberAccessExpressionSyntax)call.Expression).Name.Identifier.Text + " "
            + IndexRun.Flat(call.ArgumentList)))
        .ToList();
}
