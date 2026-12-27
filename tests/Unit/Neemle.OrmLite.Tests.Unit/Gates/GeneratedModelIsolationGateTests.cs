using System.Text.RegularExpressions;
using Neemle.OrmLite.Tests.Unit.Maintenance;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates;

// ORML-333, Architecture Decision e2290b2d (I7): test folders that load generated models must not leave state in the
// process-wide registries or clear pools they do not own. The scope is the EntityShapes, CompositeKey and LiveOnlyIndex
// folders of every project of the Unit and Integration tiers, with the shared loader tests/Common/GeneratedModel.cs. This
// is a Unit test, so it cannot see the compiled attributes of the Integration classes: it reads the SOURCE. NAMED
// RESIDUALS: it is a text gate, so it sees direct calls only (a class that drives another class's lifecycle stays a
// review duty), the collection attribute is looked for per file and not per class, and a file outside the scope is not
// seen.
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

    // A call, not the declaration of the method in the loader.
    private static readonly Regex Registers = new(@"\.\s*RunModuleInitializer\s*\(");

    private static readonly Regex ClearsAllPools = new(@"\.\s*ClearAllPools\s*\(");

    // A load with its whole argument list, nested parentheses included.
    private static readonly Regex Loads = new(
        @"GeneratedModel\s*\.\s*Of\s*\((?<arguments>(?>[^()]+|\((?<depth>)|\)(?<-depth>))*(?(depth)(?!)))\)");

    private static readonly Regex LoadStart = new(@"GeneratedModel\s*\.\s*Of\s*\(");

    private static readonly Regex Unlisted = new(@"\bunlisted\s*:\s*true\b");

    [Fact(DisplayName = "a file that runs a generated module initializer joins the non-parallel collection of its tier")]
    public void A_registering_file_is_in_a_non_parallel_collection()
    {
        var outside = Registering()
            .Where(file => !Regex.IsMatch(File.ReadAllText(file), Membership(Relative(file)), RegexOptions.Multiline))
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
        var listed = new List<string>();
        foreach (var file in Scope())
        {
            var source = File.ReadAllText(file);
            var loads = Loads.Matches(source);
            if (loads.Count != LoadStart.Matches(source).Count)
                listed.Add(Relative(file) + " (a load whose argument list could not be read)");
            listed.AddRange(loads.Where(load => !Unlisted.IsMatch(load.Groups["arguments"].Value))
                .Select(load => Relative(file) + ": " + load.Value));
        }

        Assert.True(listed.Count == 0, "GeneratedModel.Of without unlisted: true: " + string.Join("; ", listed));
    }

    [Fact(DisplayName = "no file of the scope clears every SQLite pool")]
    public void No_file_clears_all_pools()
    {
        var clearing = Scope().Where(file => ClearsAllPools.IsMatch(File.ReadAllText(file))).Select(Relative).ToArray();

        Assert.True(clearing.Length == 0, "ClearAllPools releases pools that the fixture does not own: "
            + string.Join(", ", clearing));
    }

    [Theory(DisplayName = "both collections of registering classes disable parallelization")]
    [InlineData(UnitDefinition, "\"GraphRegistry\"")]
    [InlineData(IntegrationDefinition, "Name")]
    public void The_collection_disables_parallelization(string definition, string name)
    {
        var source = File.ReadAllText(Path.Combine(Repository.Root, definition));

        Assert.Matches(new Regex(@"^\[CollectionDefinition\(" + name + @", DisableParallelization = true\)\]",
            RegexOptions.Multiline), source);
    }

    // The attribute on a line of its own, so that a comment naming it does not count.
    private static string Membership(string relative) =>
        relative.StartsWith("tests/Integration/", StringComparison.Ordinal)
            ? @"^[ \t]*\[Collection\(SqlitePoolCollection\.Name\)\]"
            : @"^[ \t]*\[Collection\(""GraphRegistry""\)\]";

    private static List<string> Registering() =>
        Scope().Where(file => Registers.IsMatch(File.ReadAllText(file))).ToList();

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
