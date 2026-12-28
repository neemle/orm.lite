using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.OrmLite.Tests.Unit.Maintenance;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates;

// ORML-333, Architecture Decision e2290b2d (I7): test folders that load generated models must not leave state in the
// process-wide registries or clear pools they do not own. The scope is the EntityShapes, CompositeKey and LiveOnlyIndex
// folders of every project of the Unit and Integration tiers, with the shared loader tests/Common/GeneratedModel.cs. This
// is a Unit test, so it cannot see the compiled attributes of the Integration classes: it reads the SOURCE, as syntax,
// so that a comment or a string counts for nothing. NAMED RESIDUALS: it sees direct calls only (a class that drives
// another class's lifecycle stays a review duty), the collection attribute is looked for per file and not per class,
// and a file outside the scope is not seen.
public sealed class GeneratedModelIsolationGateTests
{
    private const string Loader = "tests/Common/GeneratedModel.cs";

    private const string UnitDefinition =
        "tests/Unit/Neemle.OrmLite.Tests.Unit/GraphRegistryCollectionDefinition.cs";

    private const string IntegrationDefinition =
        "tests/Integration/Neemle.OrmLite.Tests.Integration/SqlitePoolCollection.cs";

    // The fewest registering files the scan must find: fewer means that it no longer reads the folders it is about.
    private const int LeastRegisteringFiles = 5;

    private static readonly string[] Folders = ["EntityShapes", "CompositeKey", "LiveOnlyIndex"];

    [Fact(DisplayName = "a file that runs a generated module initializer joins the non-parallel collection of its tier")]
    public void A_registering_file_is_in_a_non_parallel_collection()
    {
        var outside = Registering()
            .Where(file => !Joins(Parse(file), Relative(file).StartsWith("tests/Integration/", StringComparison.Ordinal)
                ? "SqlitePoolCollection.Name"
                : "\"GraphRegistry\""))
            .Select(Relative).ToArray();

        Assert.True(outside.Length == 0, "a file that calls RunModuleInitializer is outside the non-parallel collection "
            + "(Unit: [Collection(\"GraphRegistry\")], Integration: [Collection(SqlitePoolCollection.Name)]): "
            + string.Join(", ", outside));
    }

    [Fact(DisplayName = "the source scan finds at least five registering files")]
    public void The_scan_finds_the_registering_files()
    {
        var found = Registering().Select(Relative).ToArray();

        Assert.True(found.Length >= LeastRegisteringFiles,
            "the scan found " + found.Length + " registering files: " + string.Join(", ", found));
    }

    [Fact(DisplayName = "every generated model of the scope is loaded unlisted")]
    public void Every_load_is_unlisted()
    {
        var listed = Scope()
            .SelectMany(file => Loads(Parse(file)).Where(load => !IsUnlisted(load))
                .Select(load => Relative(file) + ": " + (load.Parent ?? load)))
            .Concat(Scope().Where(file => ImportsLoader(Parse(file)))
                .Select(file => Relative(file) + ": a using static or alias of GeneratedModel"))
            .ToArray();

        Assert.True(listed.Length == 0, "GeneratedModel.Of without unlisted: true: " + string.Join("; ", listed));
    }

    [Fact(DisplayName = "no file of the scope clears every SQLite pool")]
    public void No_file_clears_all_pools()
    {
        var clearing = Scope().Where(file => Names(Parse(file), "ClearAllPools")).Select(Relative).ToArray();

        Assert.True(clearing.Length == 0, "ClearAllPools releases pools that the fixture does not own: "
            + string.Join(", ", clearing));
    }

    [Theory(DisplayName = "both collections of registering classes disable parallelization")]
    [InlineData(UnitDefinition, "\"GraphRegistry\"")]
    [InlineData(IntegrationDefinition, "Name")]
    public void The_collection_disables_parallelization(string definition, string name)
    {
        var attributes = Attributes(Parse(Path.Combine(Repository.Root, definition)), "CollectionDefinition");

        Assert.Contains(attributes, arguments => arguments.Count == 2 && arguments[0].ToString() == name
            && arguments[1].NameEquals?.Name.Identifier.ValueText == "DisableParallelization"
            && arguments[1].Expression.IsKind(SyntaxKind.TrueLiteralExpression));
    }

    [Theory(DisplayName = "only the named argument unlisted: true makes a load unlisted")]
    [InlineData("GeneratedModel.Of(output, unlisted: true)", true)]
    [InlineData("GeneratedModel.Of(Run(source).Output, unlisted: true)", true)]
    [InlineData("GeneratedModel.Of(output)", false)]
    [InlineData("GeneratedModel.Of(output /* unlisted: true */)", false)]
    [InlineData("GeneratedModel.Of(Run(\"unlisted: true\").Output)", false)]
    [InlineData("GeneratedModel.Of(Run(source, unlisted: true).Output)", false)]
    [InlineData("GeneratedModel.Of(output, unlisted: false)", false)]
    [InlineData("outputs.Select(GeneratedModel.Of)", false)]
    public void A_load_is_read_as_syntax(string expression, bool unlisted) =>
        Assert.Equal(unlisted, IsUnlisted(Assert.Single(Loads(SyntaxFactory.ParseExpression(expression)))));

    private static IEnumerable<MemberAccessExpressionSyntax> Loads(SyntaxNode root) =>
        root.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>()
            .Where(access => access.Name.Identifier.ValueText == "Of"
                && access.Expression.ToString().Split('.').Last() == "GeneratedModel");

    private static bool IsUnlisted(MemberAccessExpressionSyntax load) =>
        load.Parent is InvocationExpressionSyntax call && call.Expression == load
        && call.ArgumentList.Arguments.Any(argument => argument.NameColon?.Name.Identifier.ValueText == "unlisted"
            && argument.Expression.IsKind(SyntaxKind.TrueLiteralExpression));

    [Theory(DisplayName = "any spelling that names a member counts as using it, and a comment or a string does not")]
    [InlineData("ClearAllPools()", true)]
    [InlineData("SqliteConnection.ClearAllPools()", true)]
    [InlineData("connection?.ClearAllPools()", true)]
    [InlineData("Run(SqliteConnection.ClearAllPools)", true)]
    [InlineData("Log(\"ClearAllPools()\" /* ClearAllPools() */)", false)]
    public void A_member_use_is_read_as_syntax(string expression, bool used) =>
        Assert.Equal(used, Names(SyntaxFactory.ParseExpression(expression), "ClearAllPools"));

    [Theory(DisplayName = "a using static or alias of the loader is seen")]
    [InlineData("using static Neemle.OrmLite.Tests.GeneratedModel;", true)]
    [InlineData("using Model = Neemle.OrmLite.Tests.GeneratedModel;", true)]
    [InlineData("using Neemle.OrmLite.Tests;", false)]
    public void A_loader_import_is_seen(string directive, bool imported) =>
        Assert.Equal(imported, ImportsLoader(SyntaxFactory.ParseCompilationUnit(directive)));

    // A name that refers to the member, however it is reached; the declaration of the method in the loader is not one.
    private static bool Names(SyntaxNode root, string member) =>
        root.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().Any(name => name.Identifier.ValueText == member);

    private static bool ImportsLoader(SyntaxNode root) =>
        root.DescendantNodes().OfType<UsingDirectiveSyntax>().Any(directive =>
            (directive.Alias is not null || directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
            && directive.Name?.ToString().Split('.').Last() == "GeneratedModel");

    private static IEnumerable<SeparatedSyntaxList<AttributeArgumentSyntax>> Attributes(SyntaxNode root, string name) =>
        root.DescendantNodes().OfType<AttributeSyntax>()
            .Where(attribute => attribute.Name.ToString() == name && attribute.ArgumentList is not null)
            .Select(attribute => attribute.ArgumentList!.Arguments);

    private static bool Joins(SyntaxNode root, string collection) =>
        Attributes(root, "Collection").Any(arguments => arguments.ToString() == collection);

    // Code that an #if branch leaves out has no syntax to read, so it is refused rather than passed unseen.
    private static SyntaxNode Parse(string file)
    {
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
        Assert.False(root.DescendantTrivia().Any(trivia => trivia.IsKind(SyntaxKind.DisabledTextTrivia)),
            Relative(file) + " has code behind #if, which this gate cannot read");
        return root;
    }

    private static List<string> Registering() =>
        Scope().Where(file => Names(Parse(file), "RunModuleInitializer")).ToList();

    private static string Relative(string file) =>
        Path.GetRelativePath(Repository.Root, file).Replace('\\', '/');

    // The loader and every .cs file of the scoped folders. A tier or the loader that is not there fails the test.
    private static List<string> Scope()
    {
        var loader = Path.Combine(Repository.Root, Loader);
        if (!File.Exists(loader)) throw new FileNotFoundException("loader not found: " + loader);
        var files = new List<string> { loader };
        foreach (var tier in new[] { "tests/Unit", "tests/Integration" })
            files.AddRange(Directory.GetDirectories(Path.Combine(Repository.Root, tier))
                .SelectMany(project => Folders.Select(folder => Path.Combine(project, folder)))
                .Where(Directory.Exists)
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)));
        return files;
    }
}
