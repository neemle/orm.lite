using System.Reflection;
using System.Text.RegularExpressions;
using Neemle.OrmLite.Tests.Unit.Maintenance;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates;

// ORML-316: OrmLiteOptions.Load reads ONE fixed file, appsettings.json beside the test assembly, and every Integration
// class that writes or deletes it must run alone: in the ProcessStateCollection, which disables parallelization, so
// that no other class runs beside it either (a shared name alone would only serialize its own members). CI never shows
// the race (every test step caps xUnit at one thread), so this pin states the membership on every run instead.
// It is a Unit test because it reaches no engine (the Integration tier refuses such a test, ORML-320), and so it cannot
// see the compiled attributes of the Integration classes: it reads the SOURCE of the Integration project. The expected
// set comes from the file name constant (inlined at compile time, so reflection could not find its users) and from the
// quoted file name; the check is the attribute text above each class of such a file. The collection itself is checked
// on its compiled attribute: tests/Common is one source linked into this tier too. NAMED RESIDUALS: a path to the file
// built from other parts escapes the scan (no Roslyn analysis is attempted), the attribute is read as text (an
// attribute under an #if is not told from one that is compiled), and a class of another project is not seen.
public sealed class SettingsFileCollectionPinTests
{
    private const string Project = "tests/Integration/Neemle.OrmLite.Tests.Integration";

    private static readonly string[] Tokens = ["OrmLiteOptions.DefaultSettingsFile", "\"appsettings.json\""];

    private const string ClassDeclaration =
        @"(?<attributes>(?:^[ \t]*\[[^\r\n]*\][ \t]*\r?\n)*)^[ \t]*(?:\w+[ \t]+)*class[ \t]+(?<name>\w+)";

    private static readonly string[] Known =
    [
        "PoolOptions/PoolOptionsBindingTests.cs",
        "PoolOptions/SqlitePoolOptionsTests.cs",
        "UrlOptions/UrlBindingTests.cs",
        "UrlOptions/SqliteUrlTests.cs",
        "Admission/AdmissionOptionsTests.cs",
    ];

    [Fact(DisplayName = "the collection of process-wide state does not run in parallel with any other collection")]
    public void The_collection_disables_parallelization()
    {
        var definition = typeof(ProcessStateCollection).GetCustomAttribute<CollectionDefinitionAttribute>();

        Assert.NotNull(definition);
        Assert.True(definition.DisableParallelization);
        var names = typeof(ProcessStateCollection).GetCustomAttributesData()
            .Where(d => d.AttributeType == typeof(CollectionDefinitionAttribute))
            .Select(d => d.ConstructorArguments[0].Value as string).ToList();
        Assert.Equal([ProcessStateCollection.Name], names);
    }

    [Fact(DisplayName = "the source scan finds at least the five files known to name the base settings file")]
    public void The_scan_finds_the_known_files()
    {
        var found = Scan().Select(Relative).ToArray();

        var missing = Known.Where(k => !found.Contains(k)).ToArray();
        Assert.True(missing.Length == 0, "the scan did not find: " + string.Join(", ", missing));
    }

    [Fact(DisplayName = "every Integration class that names the base settings file is in the process-state collection")]
    public void Every_class_naming_the_file_is_a_member()
    {
        var outside = new List<string>();
        foreach (var file in Scan())
        {
            var classes = Classes(File.ReadAllText(file));
            if (classes.Count == 0) outside.Add(Relative(file) + " (no class found in it)");
            outside.AddRange(classes.Where(c => !IsMember(c.Attributes)).Select(c => Relative(file) + ": " + c.Name));
        }

        Assert.True(outside.Count == 0, "a class that names the base settings file is outside the process-state "
            + "collection (add [Collection(ProcessStateCollection.Name)]): " + string.Join("; ", outside));
    }

    private static bool IsMember(string attributes) =>
        attributes.Contains("Collection(ProcessStateCollection.Name)", StringComparison.Ordinal)
        || attributes.Contains("Collection(\"" + ProcessStateCollection.Name + "\")", StringComparison.Ordinal);

    // Each class declaration with the attribute lines directly above it.
    private static List<(string Name, string Attributes)> Classes(string source) =>
        Regex.Matches(source, ClassDeclaration, RegexOptions.Multiline)
            .Select(m => (m.Groups["name"].Value, m.Groups["attributes"].Value)).ToList();

    private static string Relative(string file) =>
        Path.GetRelativePath(Path.Combine(Repository.Root, Project), file).Replace('\\', '/');

    // Every .cs file of the Integration project folder (bin and obj left out) that holds one of the tokens. A root or a
    // folder that is not there fails the test: it never skips.
    private static List<string> Scan()
    {
        var folder = Path.Combine(Repository.Root, Project);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("project folder not found: " + folder);
        var skipped = new[] { Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar,
            Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar };
        return Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !skipped.Any(s => f.Contains(s, StringComparison.Ordinal)))
            .Where(f => NamesTheFile(File.ReadAllText(f)))
            .ToList();
    }

    private static bool NamesTheFile(string source) => Tokens.Any(t => source.Contains(t, StringComparison.Ordinal));
}
