using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Neemle.OrmLite.Tests.Integration.Admission;
using Neemle.OrmLite.Tests.Integration.PoolOptions;
using Neemle.OrmLite.Tests.Integration.UrlOptions;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-316: OrmLiteOptions.Load reads ONE fixed file, appsettings.json beside the test assembly, and every class that
// writes or deletes it must run alone: in the ProcessStateCollection, which disables parallelization, so that no other
// class runs beside it either (a shared name alone would only serialize its own members). CI never shows the race
// (every test step caps xUnit at one thread), so this pin states the membership on every run instead of waiting for it.
// Two derivations that agree (0.17): the expected set is read from the SOURCE TEXT of the project (the file name
// constant is inlined at compile time, so reflection cannot find its users), the check reads the COMPILED attributes.
// The tokens below are built from parts so that this file does not match its own scan. NAMED RESIDUAL: a path to the
// file built from other parts escapes the scan (no Roslyn analysis is attempted), and so does a class in another
// project.
public sealed class SettingsFileCollectionPinTests
{
    private const string Project = "tests/Integration/Neemle.OrmLite.Tests.Integration";

    private static readonly string[] Tokens =
    [
        "OrmLiteOptions" + "." + "DefaultSettingsFile",
        "\"" + "appsettings" + ".json" + "\"",
    ];

    private static readonly string[] Known =
    [
        "PoolOptions/PoolOptionsBindingTests.cs",
        "PoolOptions/SqlitePoolOptionsTests.cs",
        "UrlOptions/UrlBindingTests.cs",
        "UrlOptions/SqliteUrlTests.cs",
        "Admission/AdmissionOptionsTests.cs",
    ];

    private static readonly Type[] KnownTypes =
    [
        typeof(PoolOptionsBindingTests),
        typeof(SqlitePoolOptionsTests),
        typeof(UrlBindingTests),
        typeof(SqliteUrlTests),
        typeof(AdmissionOptionsTests),
    ];

    [Fact(DisplayName = "the collection of process-wide state does not run in parallel with any other collection")]
    public void The_collection_disables_parallelization()
    {
        var definition = typeof(ProcessStateCollection).GetCustomAttribute<CollectionDefinitionAttribute>();

        Assert.NotNull(definition);
        Assert.True(definition.DisableParallelization);
        var names = NamesOf<CollectionDefinitionAttribute>(typeof(ProcessStateCollection));
        Assert.Equal([ProcessStateCollection.Name], names);
    }

    [Fact(DisplayName = "the five known classes that write the base settings file belong to that collection")]
    public void The_five_known_classes_are_members()
    {
        var outside = KnownTypes.Where(t => !IsMember(t)).Select(t => t.Name).ToArray();

        Assert.True(outside.Length == 0, "not in the process-state collection: " + string.Join(", ", outside));
    }

    [Fact(DisplayName = "the source scan finds at least the five files known to name the base settings file")]
    public void The_scan_finds_the_known_files()
    {
        var found = Scan().Select(f => Relative(f)).ToArray();

        var missing = Known.Where(k => !found.Contains(k)).ToArray();
        Assert.True(missing.Length == 0, "the scan did not find: " + string.Join(", ", missing));
    }

    [Fact(DisplayName = "every Integration class that names the base settings file is in that collection")]
    public void Every_class_naming_the_file_is_a_member()
    {
        var assembly = typeof(SettingsFileCollectionPinTests).Assembly;
        var outside = new List<string>();
        foreach (var file in Scan())
        {
            var names = ClassNames(File.ReadAllText(file));
            if (names.Count == 0) outside.Add(Relative(file) + " (no class found in it)");
            foreach (var name in names)
            {
                var types = assembly.GetTypes().Where(t => t.Name == name).ToArray();
                if (types.Length == 0) outside.Add(Relative(file) + ": no compiled class " + name);
                outside.AddRange(types.Where(t => !IsMember(t)).Select(t => Relative(file) + ": " + t.FullName));
            }
        }

        Assert.True(outside.Count == 0, "a class that names the base settings file is outside the process-state "
            + "collection (add [Collection(ProcessStateCollection.Name)]): " + string.Join("; ", outside));
    }

    private static bool IsMember(Type type) =>
        NamesOf<CollectionAttribute>(type).Contains(ProcessStateCollection.Name);

    // The name of a collection is the first constructor argument of the attribute, which has no property for it.
    private static List<string?> NamesOf<TAttribute>(Type type) where TAttribute : Attribute =>
        type.GetCustomAttributesData().Where(d => d.AttributeType == typeof(TAttribute))
            .Select(d => d.ConstructorArguments.Count > 0 ? d.ConstructorArguments[0].Value as string : null).ToList();

    private static List<string> ClassNames(string source) =>
        Regex.Matches(source, @"^[ \t]*(?:\[[^\]\r\n]*\][ \t]*)*(?:\w+[ \t]+)*class[ \t]+(?<name>\w+)",
                RegexOptions.Multiline)
            .Select(m => m.Groups["name"].Value).ToList();

    private static string Relative(string file) =>
        Path.GetRelativePath(Path.Combine(Root(), Project), file).Replace('\\', '/');

    // Every .cs file of the project folder (bin and obj left out, and this file) that holds one of the tokens. The root
    // is found as ConsumerBuild finds it, and a root that is not there fails the test: it never skips.
    private static List<string> Scan([CallerFilePath] string self = "")
    {
        var folder = Path.Combine(Root(), Project);
        if (!Directory.Exists(folder)) throw new InvalidOperationException("project folder not found: " + folder);
        var separators = new[] { Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar,
            Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar };
        return Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !separators.Any(s => f.Contains(s)))
            .Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(self), StringComparison.Ordinal))
            .Where(f => NamesTheFile(File.ReadAllText(f)))
            .ToList();
    }

    private static bool NamesTheFile(string source) => Tokens.Any(t => source.Contains(t, StringComparison.Ordinal));

    private static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
        throw new InvalidOperationException("Neemle.OrmLite.slnx not found above " + AppContext.BaseDirectory);
    }
}
