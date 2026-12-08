// Added in ORML-356 (no admitted test is edited). The documented residual of ORML-279 at C# 12 on Roslyn 4.8.0, the
// minimum compiler of the generator that this project is pinned to on purpose: a collection-expression key next to a
// filter is CS0121 (string[] against IndexTerm[]), so the example of docs/migrations.md spells the key as an array
// creation, which binds at every language version. The Roslyn 4.14 harness (tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14)
// holds what needs a compiler that honours [OverloadResolutionPriority]; this class holds what is true of C# 12 alone.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.OrmLite.Tests.Unit.Maintenance;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class PartialIndexDocsExampleTests
{
    private const string CollectionKey = "[\"email\"]";

    [Fact(DisplayName = "a collection-expression key next to a filter is CS0121 at C# 12")]
    public void Collection_expression_key_with_a_filter_is_ambiguous()
    {
        var compilation = Compile($"b.CreateUniqueIndex(\"i\", \"t\", {CollectionKey}, IndexCondition.Null(\"deleted_at\"));");

        Assert.Equal("CS0121", Assert.Single(ErrorIds(compilation)));
    }

    [Fact(DisplayName = "the same collection-expression key without a filter is CS0121 at C# 12, as it was before the filtered overloads")]
    public void Collection_expression_key_without_a_filter_is_ambiguous()
    {
        var compilation = Compile($"b.CreateIndex(\"i\", \"t\", {CollectionKey});");

        Assert.Equal("CS0121", Assert.Single(ErrorIds(compilation)));
    }

    [Theory(DisplayName = "an array-creation key next to a filter binds the filtered overload of its key type at C# 12")]
    [InlineData("new[] { \"email\" }", "string[]")]
    [InlineData("new string[] { \"email\" }", "string[]")]
    [InlineData("new[] { IndexTerm.Asc(\"email\") }", "Neemle.OrmLite.IndexTerm[]")]
    [InlineData("new IndexTerm[] { IndexTerm.Asc(\"email\") }", "Neemle.OrmLite.IndexTerm[]")]
    public void Array_creation_key_with_a_filter_binds(string key, string keyType)
    {
        var compilation = Compile($"b.CreateUniqueIndex(\"i\", \"t\", {key}, IndexCondition.Null(\"deleted_at\"));");

        Assert.Empty(ErrorIds(compilation));
        var method = Assert.IsAssignableFrom<IMethodSymbol>(Bound(compilation));
        Assert.Equal(4, method.Parameters.Length);
        Assert.Equal(keyType, method.Parameters[2].Type.ToDisplayString());
        Assert.Equal("Neemle.OrmLite.IndexCondition[]", method.Parameters[3].Type.ToDisplayString());
    }

    [Fact(DisplayName = "a collection of index terms with two conditions binds at C# 12, because only IndexTerm[] fits")]
    public void Collection_of_terms_with_conditions_binds()
    {
        var compilation = Compile(
            "b.CreateIndex(\"i\", \"t\", [IndexTerm.LowerOf(\"name\"), IndexTerm.Desc(\"rank\")], "
            + "IndexCondition.Of(\"status\", IndexFilterOp.Equal, \"open\"), "
            + "IndexCondition.Of(\"rank\", IndexFilterOp.GreaterOrEqual, 10L));");

        Assert.Empty(ErrorIds(compilation));
        Assert.Equal("Neemle.OrmLite.IndexTerm[]",
            Assert.IsAssignableFrom<IMethodSymbol>(Bound(compilation)).Parameters[2].Type.ToDisplayString());
    }

    [Fact(DisplayName = "the example of docs/migrations.md compiles at C# 12, and it is the example that is read, not a copy")]
    public void The_docs_example_compiles_at_csharp_12()
    {
        var example = DocsExample();

        Assert.Contains("CreateUniqueIndex(\"uq_members_email_live\"", example, StringComparison.Ordinal);
        Assert.DoesNotContain(CollectionKey, example, StringComparison.Ordinal);
        // the example is an example of a filtered index: a block that lost its filter would still compile
        Assert.Contains("IndexCondition.Null(\"deleted_at\")", example, StringComparison.Ordinal);
        Assert.Empty(ErrorIds(Compile(example)));
    }

    [Fact(DisplayName = "the docs example with its key spelled as a collection expression is CS0121 at C# 12, so the spelling is what makes it build")]
    public void The_docs_example_with_a_collection_key_is_ambiguous()
    {
        var example = DocsExample();
        var respelled = example.Replace("new[] { \"email\" }", CollectionKey, StringComparison.Ordinal);

        Assert.NotEqual(example, respelled);
        Assert.Contains("CS0121", ErrorIds(Compile(respelled)));
    }

    [Fact(DisplayName = "docs/migrations.md and the CHANGELOG state the C# 12 ambiguity of a collection-expression key and the spelling that avoids it")]
    public void The_docs_state_the_residual()
    {
        var section = Flat(PartialIndexSection());
        Assert.Contains("A collection-expression key next to a filter (`[\"email\"]`) is the same ambiguity at C# 12", section,
            StringComparison.Ordinal);
        Assert.Contains("`new[] { \"email\" }` or `new string[] { \"email\" }`", section, StringComparison.Ordinal);

        var changelog = Flat(File.ReadAllText(Path.Combine(Repository.Root, "CHANGELOG.md")));
        var at = changelog.IndexOf("A collection-expression key next to a filter", StringComparison.Ordinal);
        Assert.True(at >= 0, "CHANGELOG.md does not state the C# 12 ambiguity of a collection-expression key");
        // the statement is judged inside its own list entry: from its first words to the next entry (` - `) or the next
        // heading (` ## `), not to the end of the file, where a later entry could satisfy it
        var next = new[] { changelog.IndexOf(" - ", at, StringComparison.Ordinal), changelog.IndexOf(" ## ", at, StringComparison.Ordinal) }
            .Where(i => i > at).DefaultIfEmpty(changelog.Length).Min();
        var entry = changelog[at..next];
        Assert.Contains("is the same ambiguity at C# 12", entry, StringComparison.Ordinal);
        Assert.Contains("`new[] { \"email\" }` or `new string[] { \"email\" }`", entry, StringComparison.Ordinal);
    }

    // the first C# block of the section "Partial indexes" of docs/migrations.md
    private static string DocsExample()
    {
        var section = PartialIndexSection();
        var open = section.IndexOf("```csharp\n", StringComparison.Ordinal);
        Assert.True(open >= 0, "the section Partial indexes of docs/migrations.md has no C# block");
        var start = open + "```csharp\n".Length;
        var close = section.IndexOf("\n```", start, StringComparison.Ordinal);
        Assert.True(close > start, "the C# block of the section Partial indexes is not closed");
        return section[start..close];
    }

    private static string PartialIndexSection()
    {
        var page = File.ReadAllText(Path.Combine(Repository.Root, "docs", "migrations.md")).Replace("\r\n", "\n");
        var start = page.IndexOf("\n### Partial indexes\n", StringComparison.Ordinal);
        Assert.True(start >= 0, "docs/migrations.md has no section Partial indexes");
        var end = page.IndexOf("\n### ", start + 5, StringComparison.Ordinal);
        return end < 0 ? page[start..] : page[start..end];
    }

    private static string Flat(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");

    private static CSharpCompilation Compile(string body)
    {
        var platform = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var references = platform
            .Append(typeof(MigrationBuilder).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray();
        var source = "using Neemle.OrmLite;\n"
            + "public static class Consumer {\n"
            + "  public static void Run(MigrationBuilder b) {\n    " + body + "\n  }\n}\n";
        return CSharpCompilation.Create(
            "DocsExampleConsumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static string[] ErrorIds(CSharpCompilation compilation) =>
        compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id)
            .ToArray();

    private static IMethodSymbol? Bound(CSharpCompilation compilation)
    {
        var tree = compilation.SyntaxTrees.Single();
        var invocation = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().First();
        return compilation.GetSemanticModel(tree).GetSymbolInfo(invocation).Symbol as IMethodSymbol;
    }
}
