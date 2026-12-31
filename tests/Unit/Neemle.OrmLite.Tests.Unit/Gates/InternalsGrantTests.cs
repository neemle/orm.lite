using System.Xml.Linq;

namespace Neemle.OrmLite.Tests.Unit.Gates;

// ORML-324 (ORML-161 AD8 with its amendment A1): the InternalsVisibleTo grants of the four product projects are a CLOSED set,
// read from the project files. Every project grants the Unit assembly; Runtime grants Sql, Sqlite and Postgres (Sql since ORML-367, for
// the one text-defect detector it shares) and Sql grants Sqlite and Postgres; and ONE named exception,
// Sqlite to Neemle.OrmLite.Tests.Integration (ORML-133, the sharding statx tests). Any other grant, any Integration grant on
// Runtime, Sql or Postgres, a second Integration grant and a grant without the strong-name key fail.
public sealed class InternalsGrantTests
{
    private const string Root = "$(OrmLiteRoot).";
    private const string Unit = Root + "Tests.Unit";
    private const string Integration = Root + "Tests.Integration";

    // project -> every grant allowed besides the Unit grant, which each of them must carry
    internal static readonly IReadOnlyDictionary<string, string[]> Allowed = new Dictionary<string, string[]>
    {
        ["Runtime"] = [Root + "Sql", Root + "Sqlite", Root + "Postgres"],
        ["Sql"] = [Root + "Postgres", Root + "Sqlite"],
        ["Sqlite"] = [Integration],
        ["Postgres"] = [],
        // Core and Generator grant no assembly at all: nothing but their public surface is shared
        ["Core"] = [],
        ["Generator"] = [],
    };

    private static readonly string[] GrantsNothing = ["Core", "Generator"];

    internal static IReadOnlyList<string> Judge(string project, string csproj)
    {
        var failures = new List<string>();
        var document = XDocument.Parse(csproj);
        var grants = document.Descendants("InternalsVisibleTo")
            .Select(g => (Name: (string?)g.Attribute("Include") ?? "", Key: (string?)g.Attribute("Key"))).ToList();
        // the same grant written as an assembly attribute item: its argument is the name, it cannot carry the key
        foreach (var attribute in document.Descendants("AssemblyAttribute")
                     .Where(a => ((string?)a.Attribute("Include") ?? "").Contains("InternalsVisibleTo", StringComparison.Ordinal)))
        {
            var name = (string?)attribute.Element("_Parameter1") ?? "";
            grants.Add((name, null));
            failures.Add($"{project}: the grant to {name} is written as an AssemblyAttribute item, which cannot carry the key: use InternalsVisibleTo");
        }
        foreach (var (name, key) in grants)
            if (key != "$(OrmLitePublicKey)") failures.Add($"{project}: the grant to {name} lacks Key=\"$(OrmLitePublicKey)\"");
        var allowed = Allowed[project];
        foreach (var name in grants.Select(g => g.Name).Where(n => n != Unit && !allowed.Contains(n)))
            failures.Add($"{project}: the grant to {name} is outside the closed set");
        foreach (var name in grants.GroupBy(g => g.Name).Where(g => g.Count() > 1).Select(g => g.Key))
            failures.Add($"{project}: the grant to {name} is written more than once");
        if (GrantsNothing.Contains(project))
        {
            if (grants.Count > 0) failures.Add($"{project}: it grants no assembly, not even a Unit one");
            return failures;
        }
        if (!grants.Any(g => g.Name == Unit)) failures.Add($"{project}: there is no grant to the Unit assembly");
        var integration = grants.Where(g => g.Name.StartsWith(Integration, StringComparison.Ordinal)).ToList();
        if (project != "Sqlite" && integration.Count > 0) failures.Add($"{project}: an Integration grant is allowed on Sqlite only");
        if (integration.Count > 1) failures.Add($"{project}: a second Integration grant (the one exception is Sqlite to {Integration})");
        return failures;
    }

    private static string Csproj(string project) =>
        File.ReadAllText(Path.Combine(GeneratorRoslynParseCensusTests.Root(), "src", project, project + ".csproj"));

    [Theory(DisplayName = "the grants of a product project are inside the closed set")]
    [InlineData("Runtime")]
    [InlineData("Sql")]
    [InlineData("Sqlite")]
    [InlineData("Postgres")]
    [InlineData("Core")]
    [InlineData("Generator")]
    public void The_grants_are_closed(string project) => Assert.Empty(Judge(project, Csproj(project)));

    [Fact(DisplayName = "the one Integration grant keeps its comment in the Sqlite project file")]
    public void The_exception_is_named() => Assert.Contains("ORML-133", Csproj("Sqlite"));

    private static string Project(params (string Include, string? Key)[] grants) =>
        "<Project><ItemGroup>" + string.Concat(grants.Select(g =>
            $"<InternalsVisibleTo Include=\"{g.Include}\"" + (g.Key is null ? "" : $" Key=\"{g.Key}\"") + " />")) + "</ItemGroup></Project>";

    private const string K = "$(OrmLitePublicKey)";

    [Fact(DisplayName = "a synthetic project file inside the closed set passes")]
    public void A_closed_file_passes() => Assert.Empty(Judge("Sqlite", Project((Unit, K), (Integration, K))));

    [Theory(DisplayName = "a planted grant outside the closed set fails")]
    [InlineData("Runtime", "$(OrmLiteRoot).Tests.Unit.Ports", "outside the closed set")]
    [InlineData("Runtime", "$(OrmLiteRoot).Generator", "outside the closed set")]
    [InlineData("Sqlite", "SomeoneElse", "outside the closed set")]
    [InlineData("Postgres", "$(OrmLiteRoot).Sqlite", "outside the closed set")]
    [InlineData("Sql", "$(OrmLiteRoot).Tests", "outside the closed set")]
    [InlineData("Runtime", "$(OrmLiteRoot).Tests", "outside the closed set")]
    [InlineData("Sqlite", "$(OrmLiteRoot).Tests", "outside the closed set")]
    [InlineData("Postgres", "$(OrmLiteRoot).Tests", "outside the closed set")]
    public void A_grant_to_another_assembly_fails(string project, string name, string expected) =>
        Assert.Contains(Judge(project, Project((Unit, K), (name, K))), f => f.Contains(expected, StringComparison.Ordinal));

    [Theory(DisplayName = "an Integration grant on Runtime, Sql or Postgres fails")]
    [InlineData("Runtime")]
    [InlineData("Sql")]
    [InlineData("Postgres")]
    public void An_integration_grant_elsewhere_fails(string project) =>
        Assert.Contains(Judge(project, Project((Unit, K), (Integration, K))), f => f.Contains("Integration grant is allowed on Sqlite only", StringComparison.Ordinal));

    [Fact(DisplayName = "a second Integration grant on Sqlite fails")]
    public void A_second_integration_grant_fails() =>
        Assert.Contains(Judge("Sqlite", Project((Unit, K), (Integration, K), (Integration + ".Extra", K))), f => f.Contains("second Integration grant", StringComparison.Ordinal));

    [Fact(DisplayName = "the same grant written twice fails")]
    public void A_repeated_grant_fails() =>
        Assert.Contains(Judge("Sqlite", Project((Unit, K), (Integration, K), (Integration, K))), f => f.Contains("more than once", StringComparison.Ordinal));

    [Fact(DisplayName = "a project without the Unit grant fails")]
    public void A_missing_unit_grant_fails() =>
        Assert.Contains(Judge("Runtime", Project((Root + "Sql", K))), f => f.Contains("no grant to the Unit assembly", StringComparison.Ordinal));

    [Fact(DisplayName = "a grant without the strong-name key fails")]
    public void A_grant_without_the_key_fails() =>
        Assert.Contains(Judge("Postgres", Project((Unit, null))), f => f.Contains("lacks Key", StringComparison.Ordinal));

    // ---- every spelling of a grant, in every file that could hold one ----

    private static IEnumerable<string> ShippedFiles(string pattern) =>
        Directory.EnumerateFiles(Path.Combine(GeneratorRoslynParseCensusTests.Root(), "src"), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(d => d is "obj" or "bin"));

    [Fact(DisplayName = "every project under src is inside the closed grant set")]
    public void Every_shipped_project_is_judged()
    {
        var outside = ShippedFiles("*.csproj").Select(Path.GetFileNameWithoutExtension)
            .Where(p => !p!.StartsWith("Package", StringComparison.Ordinal) && !Allowed.ContainsKey(p))
            .OrderBy(p => p, StringComparer.Ordinal).ToList();
        Assert.Empty(outside);
    }

    // a grant is read only from the four project files and the two projects that grant nothing: none written as a source
    // attribute, none in a props or targets file (which would reach every project below it)
    [Fact(DisplayName = "no source file and no props or targets file of the library holds an InternalsVisibleTo grant")]
    public void No_grant_is_written_elsewhere()
    {
        var root = GeneratorRoslynParseCensusTests.Root();
        var files = ShippedFiles("*.cs").Concat(ShippedFiles("*.props")).Concat(ShippedFiles("*.targets"))
            .Concat(new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" }.Select(f => Path.Combine(root, f)).Where(File.Exists));
        var found = files.Where(f => File.ReadAllLines(f).Any(l => IsGrantLine(l))).Select(f => Path.GetRelativePath(root, f)).Order(StringComparer.Ordinal).ToList();
        Assert.Empty(found);
    }

    // a line that writes a grant, as code or as an item; a comment that only names the word is not a grant
    internal static bool IsGrantLine(string line)
    {
        var text = line.TrimStart();
        if (text.StartsWith("//", StringComparison.Ordinal) || text.StartsWith("///", StringComparison.Ordinal) || text.StartsWith("<!--", StringComparison.Ordinal)) return false;
        return text.Contains("InternalsVisibleTo", StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a grant written as a source attribute, an item or a props line is recognized")]
    [InlineData("[assembly: InternalsVisibleTo(\"Neemle.OrmLite.Tests.Integration\")]")]
    [InlineData("[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"X\")]")]
    [InlineData("    <InternalsVisibleTo Include=\"X\" />")]
    [InlineData("<AssemblyAttribute Include=\"System.Runtime.CompilerServices.InternalsVisibleToAttribute\">")]
    public void A_grant_line_is_found(string line) => Assert.True(IsGrantLine(line));

    [Theory(DisplayName = "a comment that names InternalsVisibleTo is not a grant")]
    [InlineData("    // the assembly the Runtime grants InternalsVisibleTo can call it")]
    [InlineData("<!-- InternalsVisibleTo is granted in the project file -->")]
    public void A_comment_is_not_a_grant(string line) => Assert.False(IsGrantLine(line));

    [Fact(DisplayName = "a grant written as an AssemblyAttribute item is refused by the closed set")]
    public void A_grant_written_as_an_assembly_attribute_is_found() =>
        Assert.NotEmpty(Judge("Sql", "<Project><ItemGroup><AssemblyAttribute Include=\"System.Runtime.CompilerServices.InternalsVisibleToAttribute\">"
            + "<_Parameter1>Neemle.OrmLite.Tests.Integration</_Parameter1></AssemblyAttribute></ItemGroup></Project>"));

    [Theory(DisplayName = "Core and Generator grant nothing: a grant on either fails")]
    [InlineData("Core")]
    [InlineData("Generator")]
    public void A_grant_on_a_project_that_grants_nothing_fails(string project) =>
        Assert.Contains(Judge(project, Project((Unit, K))), f => f.Contains("grants no assembly", StringComparison.Ordinal));
}
